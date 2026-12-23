import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter, Route, Routes, useLocation } from "react-router";
import { TooltipProvider } from "@/components/ui/tooltip";
import { periodStart } from "@/lib/shredded";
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
    dispatchId: null,
    client: "mailer",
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
        if (url.pathname !== "/api/operator/shredded")
          return json({ name: "message", html: "<p>Never sent</p>" });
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
        <TooltipProvider>
          <MemoryRouter initialEntries={[entry]}>
            <Routes>
              <Route path="/shredded" element={<ShreddedPage />} />
            </Routes>
            <Address />
          </MemoryRouter>
        </TooltipProvider>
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
    expect(screen.getByText("0 messages")).toBeInTheDocument();

    await userEvent.click(screen.getByTitle("Remove filter: Environment: dev"));
    expect(screen.getByRole("status", { name: "Address" })).toHaveTextContent("?queue2=b2");
  });

  it("offers no queue filter when the deployment names no parts of a queue's name", async () => {
    serve([shredded], []);
    show("/shredded");

    expect(await screen.findByText("December mailout")).toBeInTheDocument();
    expect(
      screen.getByText("Mail accepted and never sent. The newest 500 messages are kept."),
    ).toBeInTheDocument();
    expect(screen.getAllByRole("combobox").map((x) => x.getAttribute("aria-label"))).toEqual([
      "Reason",
      "App",
    ]);
  });

  let made = 0;
  const message = (changes: Partial<ShreddedMessage>): ShreddedMessage => ({
    ...shredded,
    name: `${String(++made).padStart(32, "0")}-55555555555555555555555555555555.html`,
    ...changes,
  });
  const mailout = ["ana", "ben", "cho"].map((who) =>
    message({
      dispatchId: "d1",
      subject: "Safety notice",
      to: `${who}@example.org`,
      tag: "Notice: Safety",
      reason: "not-allowed",
    }),
  );
  const reset = message({
    dispatchId: "d2",
    client: "learning",
    subject: "Password reset",
    to: "dee@example.com",
    cc: ["eve@example.com"],
    reason: "shredder",
  });
  // The same subject as the mailout, and no dispatch to say it belongs with it.
  const stray = message({ subject: "Safety notice", to: "fay@example.org" });
  const everything = [...mailout, reset, stray];

  const subjects = () =>
    within(screen.getByRole("table"))
      .getAllByRole("row")
      .slice(1)
      .map((row) => within(row).getByTitle(/Safety notice|Password reset/).textContent);

  it("gathers a dispatch's messages in one row, and shows them when it is opened", async () => {
    serve(everything);
    show("/shredded");

    expect(await screen.findByText("2 dispatches, 5 messages")).toBeInTheDocument();
    expect(subjects()).toEqual(["Safety notice", "Password reset", "Safety notice"]);
    expect(screen.getByText("+2")).toBeInTheDocument();
    expect(screen.getByText("+1")).toBeInTheDocument();
    expect(screen.queryByText("ben@example.org")).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Show the 3 messages" }));

    expect(screen.getByText("ben@example.org")).toBeInTheDocument();
    expect(subjects()).toHaveLength(6);
    expect(screen.getByRole("button", { name: "Hide the 3 messages" })).toHaveAttribute(
      "aria-expanded",
      "true",
    );
  });

  it("finds a recipient, copies included, and shows each message it finds", async () => {
    serve(everything);
    show("/shredded");

    await userEvent.type(await screen.findByLabelText("Search shredded mail"), "EVE@");

    expect(await screen.findByText("1 of 5 messages")).toBeInTheDocument();
    expect(subjects()).toEqual(["Password reset"]);
    expect(screen.getByRole("button", { name: "Each message" })).toHaveAttribute(
      "aria-pressed",
      "true",
    );
    expect(screen.getByRole("button", { name: "By dispatch" })).toBeDisabled();
  });

  it("filters by reason and app from the address, and clears one with its chip", async () => {
    serve(everything);
    show("/shredded?reason=none&app=mailer");

    expect(await screen.findByText("1 message of 5")).toBeInTheDocument();
    expect(screen.getByText("fay@example.org")).toBeInTheDocument();

    await userEvent.click(screen.getByTitle("Remove filter: Reason: Not recorded"));

    expect(await screen.findByText("1 dispatch, 4 messages of 5")).toBeInTheDocument();
    expect(screen.getByRole("status", { name: "Address" })).toHaveTextContent("?app=mailer");
  });

  it("steps through a dispatch in the side panel, and gives focus back when it closes", async () => {
    serve(everything);
    show("/shredded?view=messages");

    const opener = (await screen.findAllByRole("button", { name: "Safety notice" }))[1];
    await userEvent.click(opener);

    const panel = await screen.findByRole("dialog");
    expect(within(panel).getByText("Message 2 of 3 in this dispatch")).toBeInTheDocument();
    expect(within(panel).getByText("ben@example.org")).toBeInTheDocument();
    expect(within(panel).getByRole("link", { name: "d1" })).toHaveAttribute(
      "href",
      "/dispatches/d1",
    );

    await userEvent.click(within(panel).getByRole("button", { name: "Next" }));
    expect(within(panel).getByText("cho@example.org")).toBeInTheDocument();
    expect(within(panel).getByRole("button", { name: "Next" })).toBeDisabled();

    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(opener).toHaveFocus());
  });

  it("measures a period in whole days, today among them", () => {
    const now = new Date(2026, 2, 3, 15, 30);
    expect(periodStart("today", now)).toEqual(new Date(2026, 2, 3));
    expect(periodStart("7d", now)).toEqual(new Date(2026, 1, 25));
    expect(periodStart("all", now)).toBeNull();
  });
});
