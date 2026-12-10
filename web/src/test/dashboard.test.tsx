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
        handle: "hub-live",
        name: "Hub live",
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
    role: "operator",
    clients: [],
    isOperator: true,
    environment: "Local",
  };

  const couriers: Partial<Couriers> = { active: "mailgun", workerEnabled: true };

  function json(body: unknown) {
    return new Response(JSON.stringify(body), {
      status: 200,
      headers: { "content-type": "application/json" },
    });
  }

  /** The windows the dashboard was asked for, in order. */
  function serve() {
    const asked: string[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: string) => {
        const url = new URL(input, "http://clip.test");
        if (url.pathname === "/api/auth/session") return json(session);
        if (url.pathname === "/api/operator/clients") return json([{ handle: "hub-live" }]);
        if (url.pathname === "/api/operator/couriers") return json(couriers);
        if (url.pathname === "/api/operator/dashboard") {
          const days = Number(url.searchParams.get("days"));
          asked.push(String(days));
          return json(dashboard({ days }));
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
    expect(screen.getByRole("link", { name: "2" })).toHaveAttribute(
      "href",
      "/dispatches?state=held",
    );
    expect(screen.getByRole("link", { name: "Hub live" })).toHaveAttribute(
      "href",
      "/dispatches?client=hub-live",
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
    expect(await screen.findByText("Clients with mail in the last 7 days")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "7 days" })).toHaveAttribute("aria-pressed", "true");
  });
});
