import { render, screen } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { DeliverySheet } from "@/components/DeliverySheet";
import { TooltipProvider } from "@/components/ui/tooltip";
import { reasonText } from "@/lib/reasons";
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
  alwaysDeliver: [
    {
      client: "mailer",
      tag: "password-reset",
      isConfigured: true,
      isRemoved: false,
      changedBy: null,
      changedAt: null,
    },
  ],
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
  reason: "always-delivered",
  reasonDetail: "password-reset",
  removedCopies: [],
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
  function sheet(changes: Partial<Delivery>) {
    serve(couriers);
    show(
      <DeliverySheet
        delivery={{ ...delivery, ...changes }}
        canSend
        onChanged={() => {}}
        onClose={() => {}}
      />,
    );
  }

  it("says why a message was sent, and names the tag in monospace", () => {
    sheet({});

    expect(screen.getByText("Why it was sent").nextSibling).toHaveTextContent(
      "Mail tagged password-reset is always delivered",
    );
    expect(screen.getByText("password-reset")).toHaveClass("font-mono");
    expect(screen.queryByText("Copies not sent")).not.toBeInTheDocument();
  });

  it("says why a message was shredded", () => {
    sheet({ status: "shredded", reason: "not-allowed", reasonDetail: "newsletter" });

    expect(screen.getByText("Why it was shredded").nextSibling).toHaveTextContent(
      "Recipient is not on the allowed list, and mail tagged newsletter is not always delivered",
    );
  });

  it("names the copies that were left out", () => {
    sheet({ removedCopies: ["boss@example.com", "audit@example.com"] });

    expect(screen.getByText("Copies not sent").nextSibling).toHaveTextContent(
      "boss@example.com, audit@example.com",
    );
  });

  it("gives no reason where there is none", () => {
    sheet({ reason: null, reasonDetail: null });

    expect(screen.queryByText(/^Why it was/)).not.toBeInTheDocument();
  });
});

describe("reasonText", () => {
  const read = (code: string, detail: string | null = null) => {
    const text = reasonText({ code, detail });
    return text && `${text.before}${text.token ?? ""}${text.after ?? ""}`;
  };

  it("words every reason the API records", () => {
    expect(read("allowed-recipient", "@example.org")).toBe(
      "Recipient is on the allowed list (@example.org)",
    );
    expect(read("always-delivered", "password-reset")).toBe(
      "Mail tagged password-reset is always delivered",
    );
    expect(read("not-allowed", "newsletter")).toBe(
      "Recipient is not on the allowed list, and mail tagged newsletter is not always delivered",
    );
    expect(read("not-allowed")).toBe("Recipient is not on the allowed list");
    expect(read("not-alone", "40")).toBe(
      "Recipient is not on the allowed list. Mail with this tag is always delivered only when it has one recipient, and this has 40",
    );
    expect(read("shredder")).toBe("This environment was set to shred all mail");
    expect(read("shredder-test")).toBe("A courier test of the shredder, which sends nothing");
  });

  it("says nothing for a code it does not know", () => {
    expect(read("something-newer")).toBeNull();
  });
});
