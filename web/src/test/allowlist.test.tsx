import { render, screen } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { DeliverySheet } from "@/components/DeliverySheet";
import { TooltipProvider } from "@/components/ui/tooltip";
import type { Couriers, Delivery } from "@/lib/types";
import { CouriersPage } from "@/routes/CouriersPage";

afterEach(() => vi.unstubAllGlobals());

const couriers: Couriers = {
  environment: "test",
  active: "mailgun",
  configured: "mailgun",
  mailgunDomains: ["mg.example.org"],
  receivesEvents: true,
  allowedRecipients: ["tester@example.org"],
  alwaysDeliver: [{ client: "mailer", tag: "password-reset" }],
  workerEnabled: true,
  retainDays: 30,
};

const delivery: Delivery = {
  deliveryId: "22222222-2222-2222-2222-222222222222",
  number: 1,
  address: "customer@example.com",
  name: null,
  status: "delivered",
  attempts: 1,
  courier: "mailgun",
  courierMessageId: "<1@mg.example.org>",
  pastAllowList: true,
  error: null,
  sentAt: "2026-12-10T10:00:00Z",
  settledAt: "2026-12-10T10:00:05Z",
  updatedAt: "2026-12-10T10:00:05Z",
};

/** Answers the couriers request, and refuses anything else the page asks for. */
function serve(body: Couriers) {
  vi.stubGlobal(
    "fetch",
    vi.fn(async (input: string) => {
      const url = new URL(input, "http://clip.test");
      if (url.pathname === "/api/operator/couriers")
        return new Response(JSON.stringify(body), {
          status: 200,
          headers: { "content-type": "application/json" },
        });
      return new Response(null, { status: 404 });
    }),
  );
}

function show(ui: React.ReactNode) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={queryClient}>
      <TooltipProvider>
        <MemoryRouter>{ui}</MemoryRouter>
      </TooltipProvider>
    </QueryClientProvider>,
  );
}

describe("CouriersPage", () => {
  it("names each client's tag that goes past the allow-list", async () => {
    serve(couriers);
    show(<CouriersPage />);

    expect(await screen.findByText("Always delivered")).toBeInTheDocument();
    expect(screen.getByText("mailer")).toHaveClass("font-mono");
    expect(screen.getByText("password-reset")).toHaveClass("font-mono");
  });

  it("leaves the rules out when there is no list for them to get past", async () => {
    serve({ ...couriers, allowedRecipients: [] });
    show(<CouriersPage />);

    expect(await screen.findByText("everyone")).toBeInTheDocument();
    expect(screen.queryByText("Always delivered")).not.toBeInTheDocument();
  });
});

describe("DeliverySheet", () => {
  const past = /Sent past it, because Clip always delivers this client's mail with this tag/;

  it("says when a message reached a recipient off the allow-list", () => {
    serve(couriers);
    show(<DeliverySheet delivery={delivery} canSend onChanged={() => {}} onClose={() => {}} />);

    expect(screen.getByText("Allow-list")).toBeInTheDocument();
    expect(screen.getByText(past)).toBeInTheDocument();
  });

  it("says nothing about the allow-list for any other message", () => {
    serve(couriers);
    show(
      <DeliverySheet
        delivery={{ ...delivery, pastAllowList: false }}
        canSend
        onChanged={() => {}}
        onClose={() => {}}
      />,
    );

    expect(screen.queryByText("Allow-list")).not.toBeInTheDocument();
    expect(screen.queryByText(past)).not.toBeInTheDocument();
  });
});
