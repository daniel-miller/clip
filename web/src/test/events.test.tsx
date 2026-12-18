import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter, Route, Routes, useLocation } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { EventPage } from "@/routes/EventPage";
import { EventsPage } from "@/routes/EventsPage";
import type { Client, ReportedEvent, Session } from "@/lib/types";

afterEach(() => vi.unstubAllGlobals());

describe("EventsPage", () => {
  const operator: Session = {
    email: "ana@example.org",
    company: "acme",
    role: "operator",
    clients: [],
    isOperator: true,
    environment: "Local",
  };

  const clients: Partial<Client>[] = [{ handle: "mailer", name: "Mailer", outsideMailDomains: [] }];

  const bounced: ReportedEvent = {
    eventId: "11111111-1111-1111-1111-111111111111",
    courier: "mailgun",
    type: "failed",
    severity: "permanent",
    recipient: "reader@example.org",
    reason: "No such user",
    code: "550",
    courierMessageId: "abc@mg.example.org",
    account: "acct-main",
    accountName: "Main account",
    domain: "mg.example.org",
    queue: "prod-a1",
    credential: "key-1",
    occurredAt: "2026-12-14T18:00:00Z",
    receivedAt: "2026-12-14T18:00:02Z",
    deliveryId: "22222222-2222-2222-2222-222222222222",
    dispatchId: "33333333-3333-3333-3333-333333333333",
    dispatchLabel: "December mailout",
    clientHandle: "mailer",
    clientName: "Mailer",
  };

  const stray: ReportedEvent = {
    ...bounced,
    eventId: "44444444-4444-4444-4444-444444444444",
    occurredAt: "2026-12-05T18:00:00Z",
    receivedAt: "2026-12-05T18:00:02Z",
    type: "delivered",
    severity: null,
    recipient: "stranger@example.org",
    account: "acct-other",
    accountName: null,
    domain: "mail.example.com",
    queue: null,
    credential: "robot@mail.example.com",
    reason: null,
    code: null,
    deliveryId: null,
    dispatchId: null,
    dispatchLabel: null,
    clientHandle: null,
    clientName: null,
  };

  function json(body: unknown) {
    return new Response(JSON.stringify(body), {
      status: 200,
      headers: { "content-type": "application/json" },
    });
  }

  /** The list requests, as the query strings they were made with. */
  function serve(
    items: ReportedEvent[],
    session: Session = operator,
    served: Partial<Client>[] = clients,
  ) {
    const asked: URLSearchParams[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: string) => {
        const url = new URL(input, "http://clip.test");
        if (url.pathname === "/api/auth/session") return json(session);
        if (url.pathname === "/api/operator/clients") return json(served);
        if (url.pathname === "/api/operator/events/accounts")
          return json([
            { account: "acct-main", name: "Main account" },
            { account: "acct-other", name: null },
          ]);
        if (url.pathname === "/api/operator/events/queues")
          return json([
            { label: "Environment", values: ["dev", "prod"] },
            { label: "Partition", values: ["a1", "b2"] },
          ]);
        if (url.pathname === "/api/operator/events/missing")
          return new Response("{}", {
            status: 404,
            headers: { "content-type": "application/json" },
          });
        if (url.pathname.startsWith("/api/operator/events/"))
          return json({
            ...bounced,
            payload: '{"event":"failed","recipient":"reader@example.org"}',
          });
        asked.push(url.searchParams);
        // One page, newest first, so its last event is the oldest.
        const oldestAt = items.at(-1)?.receivedAt ?? null;
        return json({ items, total: items.length, oldestAt, page: 1, pageSize: 25 });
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
            <Route path="/events" element={<EventsPage />} />
            <Route path="/events/:eventId" element={<EventPage />} />
          </Routes>
          <Address />
        </MemoryRouter>
      </QueryClientProvider>,
    );
  }

  const listed = (asked: URLSearchParams[]) => asked.filter((q) => q.get("pageSize") === "25");

  it("lists each event with the mail it is about, or says it matched none", async () => {
    serve([bounced, stray]);
    show("/events");

    expect(await screen.findByText("reader@example.org")).toBeInTheDocument();
    expect(screen.getByText("failed, permanent")).toBeInTheDocument();

    // A worded link opens the event. The time and the address are text, so neither is taken for one.
    expect(screen.getAllByRole("link", { name: /^View the event of / })[0]).toHaveAttribute(
      "href",
      "/events/11111111-1111-1111-1111-111111111111",
    );
    expect(screen.queryByRole("link", { name: "reader@example.org" })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: "December mailout" })).toHaveAttribute(
      "href",
      "/dispatches/33333333-3333-3333-3333-333333333333",
    );
    expect(screen.getByText("Not sent through this Clip")).toBeInTheDocument();

    // The sender's queue, and for mail with none, what it was sent with.
    expect(screen.getByText("prod-a1")).toBeInTheDocument();
    expect(screen.getByText("robot@mail.example.com")).toBeInTheDocument();

    // Where each came from: the account by its name, or by its id when it has none.
    expect(screen.getByText("Main account")).toBeInTheDocument();
    expect(screen.getByText("acct-other")).toBeInTheDocument();
    expect(screen.getByText("mail.example.com")).toBeInTheDocument();
    expect(
      screen.getByText("2 events reported by the couriers since 2026-12-05, newest first"),
    ).toBeInTheDocument();
  });

  it("asks for what the address filters by, and chips each filter", async () => {
    const asked = serve([]);
    show("/events?type=failed&client=mailer&account=acct-main&matched=false&search=reader");

    expect(await screen.findByTitle("Remove filter: failed")).toBeInTheDocument();
    expect(await screen.findByTitle("Remove filter: Mailer")).toBeInTheDocument();
    expect(screen.getByTitle("Remove filter: Not sent through this Clip")).toBeInTheDocument();

    await waitFor(() => expect(listed(asked).length).toBeGreaterThan(0));
    const first = listed(asked).at(-1)!;
    expect(first.get("type")).toBe("failed");
    expect(first.get("client")).toBe("mailer");
    expect(first.get("account")).toBe("acct-main");
    expect(screen.getByTitle("Remove filter: Main account")).toBeInTheDocument();
    expect(first.get("matched")).toBe("false");
    expect(first.get("search")).toBe("reader");

    expect(await screen.findByText("No event matches these filters")).toBeInTheDocument();
  });

  it("opens an event on a page of its own, with what the courier sent", async () => {
    const user = userEvent.setup();
    serve([bounced]);
    show("/events?type=failed");

    await user.click(await screen.findByRole("link", { name: /^View the event of / }));

    expect(await screen.findByText(/Reported by mailgun/)).toBeInTheDocument();
    expect(screen.getByText("failed, permanent")).toBeInTheDocument();
    expect(screen.getByText("No such user")).toBeInTheDocument();
    expect(screen.getByText("Main account")).toBeInTheDocument();
    expect(screen.getByText("mg.example.org")).toBeInTheDocument();
    expect(screen.getByText(/"event": "failed"/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "December mailout" })).toHaveAttribute(
      "href",
      "/dispatches/33333333-3333-3333-3333-333333333333",
    );
    expect(screen.getByRole("link", { name: "Events" })).toHaveAttribute("href", "/events");
  });

  it("filters by the parts of a queue's name, under the names the deployment gives them", async () => {
    // The filters live in the address, so a filtered list is one a person can be sent.
    const asked = serve([bounced]);
    show("/events?queue1=dev&queue2=b2");

    await screen.findByText("reader@example.org");
    expect(await screen.findByRole("combobox", { name: "Environment" })).toHaveTextContent("dev");
    expect(screen.getByRole("combobox", { name: "Partition" })).toHaveTextContent("b2");

    await waitFor(() =>
      expect(
        asked.some((query) => query.get("queue1") === "dev" && query.get("queue2") === "b2"),
      ).toBe(true),
    );
    expect(screen.getByTitle("Remove filter: Environment: dev")).toBeInTheDocument();
  });

  it("says so when the address names no event the person can see", async () => {
    serve([]);
    show("/events/missing");

    expect(await screen.findByText("Event not found")).toBeInTheDocument();
  });

  it("offers a manager no filter for mail that is not theirs", async () => {
    serve([bounced], { ...operator, role: "manager", isOperator: false, clients: ["mailer"] });
    show("/events");

    expect(await screen.findByText("reader@example.org")).toBeInTheDocument();
    expect(screen.queryByRole("combobox", { name: "Mail" })).not.toBeInTheDocument();
    expect(screen.queryByRole("combobox", { name: "Client" })).not.toBeInTheDocument();
    expect(screen.getByRole("combobox", { name: "Event" })).toBeInTheDocument();

    // The count says whose mail it counts, because an operator's total is a different one.
    expect(
      screen.getByText(
        "1 event about mail Mailer sent through Clip since 2026-12-14, newest first",
      ),
    ).toBeInTheDocument();
  });

  it("offers a manager no choice of courier account", async () => {
    // Sent an operator's link, a manager still sees what it asks for and can clear it.
    serve([bounced], { ...operator, role: "manager", isOperator: false, clients: ["mailer"] });
    show("/events?account=acct-main");

    expect(await screen.findByTitle("Remove filter: Main account")).toBeInTheDocument();
    expect(screen.queryByRole("combobox", { name: "Account" })).not.toBeInTheDocument();
  });

  it("tells a manager which domain's other mail they see, and lets them pick it out", async () => {
    serve(
      [bounced, { ...stray, domain: "mg.example.org" }],
      { ...operator, role: "manager", isOperator: false, clients: ["mailer"] },
      [{ handle: "mailer", name: "Mailer", outsideMailDomains: ["mg.example.org"] }],
    );
    show("/events");

    expect(await screen.findByText("stranger@example.org")).toBeInTheDocument();
    expect(
      screen.getByText(
        "2 events about mail Mailer sent through Clip and all mail from mg.example.org since 2026-12-05, newest first",
      ),
    ).toBeInTheDocument();
    expect(screen.getByRole("combobox", { name: "Mail" })).toBeInTheDocument();
  });
});
