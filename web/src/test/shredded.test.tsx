import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter, Route, Routes, useLocation } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ShreddedPage } from "@/routes/ShreddedPage";
import type { EventQueuePart, ShreddedMessage } from "@/lib/types";

afterEach(() => vi.unstubAllGlobals());

describe("ShreddedPage", () => {
  const shredded: ShreddedMessage = {
    name: "44444444444444444444444444444444-55555555555555555555555555555555.html",
    writtenAt: "2026-12-14T18:00:00Z",
    bytes: 2048,
    deliveryId: "44444444-4444-4444-4444-444444444444",
    domain: "mg.example.org",
    from: "noreply@mg.example.org",
    to: "reader@example.org",
    cc: [],
    bcc: [],
    subject: "December mailout",
    tag: null,
    queue: "dev-b2",
    reason: null,
    reasonDetail: null,
  };

  function json(body: unknown) {
    return new Response(JSON.stringify(body), {
      status: 200,
      headers: { "content-type": "application/json" },
    });
  }

  const named: EventQueuePart[] = [
    { label: "Environment", values: ["dev", "prod"] },
    { label: "Partition", values: ["a1", "b2"] },
  ];

  /** The list requests, as the query strings they were made with. */
  function serve(items: ShreddedMessage[], parts: EventQueuePart[] = named) {
    const asked: URLSearchParams[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: string) => {
        const url = new URL(input, "http://clip.test");
        if (url.pathname === "/api/operator/shredded/queues") return json(parts);
        asked.push(url.searchParams);
        // The server does the picking; this one answers only an unfiltered list.
        const picked = url.searchParams.has("queue1") || url.searchParams.has("queue2");
        return json({ isWriting: true, keep: 500, items: picked ? [] : items });
      }),
    );
    return asked;
  }

  function Address() {
    return <output aria-label="Address">{useLocation().search}</output>;
  }

  function show(entry: string) {
    const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={queryClient}>
        <MemoryRouter initialEntries={[entry]}>
          <Routes>
            <Route path="/shredded" element={<ShreddedPage />} />
          </Routes>
          <Address />
        </MemoryRouter>
      </QueryClientProvider>,
    );
  }

  it("filters by the parts of a queue's name, under the names the deployment gives them", async () => {
    const asked = serve([shredded]);
    show("/shredded?queue1=dev&queue2=b2");

    expect(await screen.findByRole("combobox", { name: "Environment" })).toHaveTextContent("dev");
    expect(screen.getByRole("combobox", { name: "Partition" })).toHaveTextContent("b2");
    await waitFor(() =>
      expect(
        asked.some((query) => query.get("queue1") === "dev" && query.get("queue2") === "b2"),
      ).toBe(true),
    );

    // Nothing matched, and that reads as filtered rather than as nothing shredded.
    expect(
      await screen.findByText("No shredded message matches these filters"),
    ).toBeInTheDocument();
    expect(screen.getByText("0 match these filters")).toBeInTheDocument();

    await userEvent.click(screen.getByTitle("Remove filter: Environment: dev"));
    expect(screen.getByRole("status", { name: "Address" })).toHaveTextContent("?queue2=b2");
  });

  it("offers no filter when the deployment names no parts of a queue's name", async () => {
    serve([shredded], []);
    show("/shredded");

    expect(await screen.findByText("December mailout")).toBeInTheDocument();
    expect(screen.getByText("1 message accepted and not sent, newest first")).toBeInTheDocument();
    expect(screen.queryByRole("combobox")).not.toBeInTheDocument();
  });
});
