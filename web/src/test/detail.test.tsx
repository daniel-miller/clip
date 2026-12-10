import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter, Route, Routes } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SystemIdentifiers } from "@/components/SystemIdentifiers";
import { TooltipProvider } from "@/components/ui/tooltip";
import { DispatchPage } from "@/routes/DispatchPage";
import type { Dispatch } from "@/lib/types";

afterEach(() => vi.unstubAllGlobals());

describe("SystemIdentifiers", () => {
  it("keeps the ids out of sight until asked for", async () => {
    const user = userEvent.setup();
    render(<SystemIdentifiers ids={[{ label: "Dispatch", value: "d-1234" }]} />);

    const toggle = screen.getByRole("button", { name: "System identifiers" });
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText("d-1234")).not.toBeInTheDocument();

    await user.click(toggle);

    expect(toggle).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByText("d-1234")).toBeInTheDocument();
  });

  it("shows nothing when there is no id to show", () => {
    const { container } = render(<SystemIdentifiers ids={[]} />);
    expect(container).toBeEmptyDOMElement();
  });
});

describe("DispatchPage", () => {
  const id = "11111111-1111-1111-1111-111111111111";

  const dispatch: Dispatch = {
    dispatchId: id,
    clientHandle: "mailer",
    clientName: "Mailer",
    label: "Newsletter",
    subject: "Hello",
    state: "ready",
    domain: "mg.example.org",
    fromName: null,
    fromAddress: "news@mg.example.org",
    replyTo: null,
    tag: null,
    sendAt: null,
    deliveryCount: 3,
    deliveries: { pending: 3 },
    createdAt: "2026-11-23T10:00:00Z",
    sealedAt: "2026-11-23T10:00:00Z",
    completedAt: null,
    heldAt: null,
    heldBy: null,
    cancelledAt: null,
    cancelledBy: null,
    sweptAt: null,
  };

  function json(body: unknown) {
    return new Response(JSON.stringify(body), {
      status: 200,
      headers: { "content-type": "application/json" },
    });
  }

  /** The delivery list requests, as the query strings they were made with. */
  function serve() {
    const asked: URLSearchParams[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: string) => {
        const url = new URL(input, "http://clip.test");
        if (url.pathname === `/api/operator/dispatches/${id}`) return json(dispatch);
        asked.push(url.searchParams);
        return json({ items: [], total: 0, page: 1, pageSize: 25 });
      }),
    );
    return asked;
  }

  function show() {
    const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={queryClient}>
        <TooltipProvider>
          <MemoryRouter initialEntries={[`/dispatches/${id}`]}>
            <Routes>
              <Route path="/dispatches/:dispatchId" element={<DispatchPage />} />
            </Routes>
          </MemoryRouter>
        </TooltipProvider>
      </QueryClientProvider>,
    );
  }

  it("groups the dispatch into cards, and says quietly what is not set", async () => {
    serve();
    show();

    expect(await screen.findByRole("heading", { name: "The message" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Timeline" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Where they stand" })).toBeInTheDocument();

    expect(screen.getByText("Mailer · 3 recipients · submitted 2026-11-23")).toBeInTheDocument();
    expect(screen.getByText("As soon as possible")).toBeInTheDocument();
    expect(screen.getAllByText("not set")).toHaveLength(2);
    expect(screen.getByRole("link", { name: "Dispatches" })).toHaveAttribute("href", "/dispatches");
  });

  it("asks for the first page of deliveries in a status, and chips it until it is cleared", async () => {
    const user = userEvent.setup();
    const asked = serve();
    show();

    await user.click(await screen.findByRole("combobox", { name: "Status" }));
    await user.click(await screen.findByRole("option", { name: "Failed" }));

    await waitFor(() => expect(asked.at(-1)?.get("status")).toBe("failed"));
    const last = asked.at(-1)!;
    expect(last.get("page")).toBe("1");
    expect(last.get("pageSize")).toBe("25");
    expect(await screen.findByText("No delivery matches these filters")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Failed" }));

    await waitFor(() => expect(asked.at(-1)?.get("status")).toBeNull());
    expect(screen.queryByRole("button", { name: "Failed" })).not.toBeInTheDocument();
  });
});
