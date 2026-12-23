import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { TooltipProvider } from "@/components/ui/tooltip";
import { DashboardPage } from "@/routes/DashboardPage";
import { flowOf } from "@/lib/status";
import type { Couriers, Dashboard, Session } from "@/lib/types";

afterEach(() => vi.unstubAllGlobals());

const AS_OF = "2026-12-10T18:00:00Z";

function dashboard(over: Partial<Dashboard> = {}): Dashboard {
  return {
    asOf: AS_OF,
    days: 1,
    dispatches: 3,
    messages: 1240,
    deliveries: { delivered: 1200, queued: 30, failed: 7, rejected: 3 },
    held: 2,
    open: 0,
    waiting: 0,
    oldestDueAt: null,
    lastSentAt: "2026-12-10T17:55:00Z",
    clients: [
      {
        handle: "acme-live",
        name: "Acme live",
        dispatches: 3,
        messages: 1240,
        deliveries: { delivered: 1200, queued: 30, failed: 7, rejected: 3 },
        lastSubmittedAt: "2026-12-10T17:50:00Z",
      },
    ],
    ...over,
  };
}

describe("flowOf", () => {
  it.each([
    ["Behind", { oldestDueAt: "2026-12-10T17:54:00Z", waiting: 4 }],
    ["Sending", { oldestDueAt: "2026-12-10T17:59:50Z", waiting: 4 }],
    ["Scheduled", { oldestDueAt: null, waiting: 4 }],
    ["All sent", { oldestDueAt: null, waiting: 0 }],
  ] as const)("says %s", (label, over) => {
    expect(flowOf(dashboard(over)).label).toBe(label);
  });
});

describe("DashboardPage", () => {
  const session: Session = {
    email: "ana@example.org",
    company: "acme",
    isOperator: true,
    environment: "Local",
  };

  const couriers: Partial<Couriers> = {
    environment: "Test",
    active: "mailgun",
    workerEnabled: true,
    allowedRecipients: ["@example.org"],
    alwaysDeliver: [],
  };

  function json(body: unknown) {
    return new Response(JSON.stringify(body), {
      status: 200,
      headers: { "content-type": "application/json" },
    });
  }

  /** The windows the dashboard was asked for, in order. */
  function serve(over: Partial<Dashboard> = {}, courier: Partial<Couriers> = {}) {
    const asked: string[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: string) => {
        const url = new URL(input, "http://clip.test");
        if (url.pathname === "/api/auth/session") return json(session);
        if (url.pathname === "/api/operator/clients") return json([{ handle: "acme-live" }]);
        if (url.pathname === "/api/operator/couriers") return json({ ...couriers, ...courier });
        if (url.pathname === "/api/operator/dashboard") {
          const days = Number(url.searchParams.get("days"));
          asked.push(String(days));
          return json(dashboard({ days, ...over }));
        }
        return new Response(null, { status: 404 });
      }),
    );
    return asked;
  }

  function show() {
    const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={queryClient}>
        <TooltipProvider>
          <MemoryRouter>
            <DashboardPage />
          </MemoryRouter>
        </TooltipProvider>
      </QueryClientProvider>,
    );
  }

  it("adds failed and rejected together, and links each number to the list it came from", async () => {
    serve();
    show();

    expect(await screen.findAllByText("1,240")).toHaveLength(2);
    expect(screen.getByText("10")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Held mailouts/ })).toHaveAttribute(
      "href",
      "/mailouts?state=held",
    );
    expect(screen.getByRole("link", { name: /Open mailouts/ })).toHaveAttribute(
      "href",
      "/mailouts?state=open",
    );
    expect(await screen.findByRole("link", { name: "1 app" })).toHaveAttribute("href", "/apps");
    expect(screen.getByRole("link", { name: "Acme live" })).toHaveAttribute(
      "href",
      "/mailouts?app=acme-live",
    );
    expect(await screen.findByRole("link", { name: "mailgun" })).toHaveAttribute(
      "href",
      "/couriers",
    );
  });

  it("asks for the window chosen, and names it in the headings", async () => {
    const user = userEvent.setup();
    const asked = serve();
    show();

    expect(await screen.findByText("Submitted in the last 24 hours")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "7 days" }));

    await waitFor(() => expect(asked).toContain("7"));
    expect(await screen.findByText("Submitted in the last 7 days")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "7 days" })).toHaveAttribute("aria-pressed", "true");
  });

  it("leads with the flow, and says when the last message went in full", async () => {
    serve();
    show();

    const flow = await screen.findByRole("region", { name: "Mail flow" });
    expect(flow).toHaveTextContent("All sent");
    expect(flow).toHaveTextContent("Nothing is waiting to be sent");
    expect(flow).toHaveTextContent(/Last message sent 2026-12-10 \d\d:55 .*\(/);
    expect(flow).toHaveTextContent("Behind after 5 min");

    // Held mailouts do not make the flow behind, and are still pointed at.
    expect(screen.getByRole("link", { name: "2 held" })).toHaveAttribute(
      "href",
      "/mailouts?state=held",
    );
    expect(screen.queryByRole("link", { name: "Review held mailouts" })).toBeNull();
  });

  it("says first who mail reaches, outside live", async () => {
    serve();
    show();

    const reach = await screen.findByRole("region", { name: "Who mail reaches" });
    expect(reach).toHaveTextContent("Mail reaches only @example.org");
    const flow = await screen.findByRole("region", { name: "Mail flow" });
    expect(reach.compareDocumentPosition(flow)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
  });

  it("does not say who mail reaches on live", async () => {
    serve({}, { environment: "live", allowedRecipients: [] });
    show();

    expect(await screen.findByRole("link", { name: "mailgun" })).toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Who mail reaches" })).toBeNull();
  });

  it("says how long a message has been due once the mail is behind", async () => {
    serve({ oldestDueAt: "2026-12-10T15:46:00Z", waiting: 38 });
    show();

    const flow = await screen.findByRole("region", { name: "Mail flow" });
    expect(flow).toHaveTextContent("Behind");
    expect(flow).toHaveTextContent("A message has been due for 2 h 14 min and has not been sent");
    expect(flow).toHaveTextContent("2 mailouts held and 10 messages failed in the last 24 hours.");
    expect(flow).toHaveTextContent("Behind: over 5 min");
    expect(screen.getByRole("link", { name: "Review held mailouts" })).toHaveAttribute(
      "href",
      "/mailouts?state=held",
    );
  });

  it("gives each outcome its share, and never rounds a part to nothing or to all", async () => {
    serve({ messages: 1000, deliveries: { delivered: 995, failed: 2, queued: 3 } });
    show();

    expect(await screen.findByText(">99% of messages")).toBeInTheDocument();
    expect(screen.getAllByText("<1% of messages")).toHaveLength(2);
    expect(screen.queryByText("Shredded or cancelled")).toBeNull();
  });

  it("counts shredded and cancelled mail as an outcome, so the parts add up", async () => {
    serve({ messages: 40, deliveries: { shredded: 30, cancelled: 10 } });
    show();

    expect(await screen.findByText("Shredded or cancelled")).toBeInTheDocument();
    expect(screen.getByText("100% of messages")).toBeInTheDocument();
  });

  it("says one thing when the window holds no mail", async () => {
    serve({ dispatches: 0, messages: 0, deliveries: {}, clients: [] });
    show();

    expect(
      await screen.findByText("No mail was submitted in the last 24 hours"),
    ).toBeInTheDocument();
    expect(screen.getByText("Pick a longer period to see earlier mail.")).toBeInTheDocument();
    expect(screen.queryByText("Mailouts")).toBeNull();
    expect(screen.queryByText("By app")).toBeNull();
  });
});
