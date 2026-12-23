import { render, screen } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AllowListPanel } from "@/components/AllowListPanel";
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
  const added = {
    client: "learning",
    tag: "enrolment",
    isConfigured: false,
    isRemoved: false,
    changedBy: "operator/ben@example.org",
    changedAt: "2026-12-21T14:32:00Z",
  };

  it("leads with who mail reaches while there is an allow-list", async () => {
    serve({ ...couriers, allowedRecipients: ["a@example.org", "b@example.org", "@example.net"] });
    show(<CouriersPage />);

    expect(
      await screen.findByText("Mail reaches only a@example.org, b@example.org and @example.net"),
    ).toBeInTheDocument();
    expect(
      screen.getByText("Everything else is shredded, except 1 always-delivered tag."),
    ).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "See shredded mail" })).toHaveAttribute(
      "href",
      "/shredded",
    );
  });

  it("counts a long allow-list, and claims no exception when there are no tags", async () => {
    serve({
      ...couriers,
      allowedRecipients: ["@a.org", "@b.org", "@c.org", "@d.org"],
      alwaysDeliver: [{ ...added, isRemoved: true }],
    });
    show(<CouriersPage />);

    expect(
      await screen.findByText("Mail reaches only 4 addresses and domains"),
    ).toBeInTheDocument();
    expect(screen.getByText("Everything else is shredded.")).toBeInTheDocument();
    expect(screen.getByText("No tags are always delivered.")).toBeInTheDocument();
    expect(screen.queryByText("enrolment")).not.toBeInTheDocument();
  });

  it("lists each client's tag that goes past the allow-list, and who added it", async () => {
    serve({ ...couriers, alwaysDeliver: [...couriers.alwaysDeliver, added] });
    show(<CouriersPage />);

    expect(await screen.findByRole("table", { name: "Always delivered" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "mailer" })).toHaveAttribute("href", "/clients/mailer");
    expect(screen.getByText("password-reset")).toHaveClass("font-mono");
    expect(screen.getByText("Added on the client's page by ben@example.org")).toBeInTheDocument();
  });

  it("says mail reaches everyone, and leaves the rules out, when there is no list", async () => {
    serve({ ...couriers, environment: "live", allowedRecipients: [] });
    show(<CouriersPage />);

    expect(await screen.findByText("Mail reaches everyone it is addressed to")).toBeInTheDocument();
    expect(screen.getByText("live")).toHaveClass("bg-env-live");
    expect(screen.queryByText("Always delivered")).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "See shredded mail" })).not.toBeInTheDocument();
  });

  it("says nobody is reached while the shredder stands in for configuration's courier", async () => {
    serve({ ...couriers, active: "shredder" });
    show(<CouriersPage />);

    expect(await screen.findByText("Mail reaches nobody")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Courier: Shredder" })).toBeInTheDocument();
    expect(screen.getByText(/Chosen on the Settings page in place of/)).toBeInTheDocument();
    expect(screen.getByText(/Not in force while Shredder is the courier/)).toBeInTheDocument();
    expect(screen.queryByText("Sending domains")).not.toBeInTheDocument();
  });

  it("does not promise delivery to everyone when the shredder runs without a list", async () => {
    serve({ ...couriers, active: "shredder", allowedRecipients: [] });
    show(<CouriersPage />);

    expect(await screen.findByText("No list is set.")).toBeInTheDocument();
    expect(screen.queryByText(/reaches everyone/)).not.toBeInTheDocument();
  });

  it("says when delivery events are refused, and links to them when they are not", async () => {
    serve({ ...couriers, receivesEvents: false });
    show(<CouriersPage />);

    expect(await screen.findByText("Refused, no signing key")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "See delivery events" })).not.toBeInTheDocument();
  });
});

describe("AllowListPanel", () => {
  const added = {
    client: "learning",
    tag: "enrolment",
    isConfigured: false,
    isRemoved: false,
    changedBy: "operator/ben@example.org",
    changedAt: "2026-12-21T14:32:00Z",
  };

  it("names what is delivered and what is shredded behind an allow-list", async () => {
    serve({ ...couriers, alwaysDeliver: [...couriers.alwaysDeliver, added] });
    show(<AllowListPanel />);

    expect(await screen.findByText(/only the mail below is delivered/)).toBeInTheDocument();
    expect(screen.getByText("tester@example.org")).toHaveClass("font-mono");
    expect(screen.getByRole("link", { name: "mailer" })).toHaveAttribute("href", "/clients/mailer");
    expect(screen.getByText(/added by ben@example.org on 2026-12-21/)).toBeInTheDocument();
    expect(screen.getByText("A message to anyone else")).toBeInTheDocument();
    expect(screen.getByText(/A dispatch of more than one message/)).toBeInTheDocument();
  });

  it("says every message is shredded while the shredder carries the mail", async () => {
    serve({ ...couriers, active: "shredder" });
    show(<AllowListPanel />);

    expect(await screen.findByText("every message is shredded")).toBeInTheDocument();
    expect(screen.getByText("Every message, to anyone")).toBeInTheDocument();
  });

  it("says every message is delivered when there is no list", async () => {
    serve({ ...couriers, allowedRecipients: [] });
    show(<AllowListPanel />);

    expect(await screen.findByText("every message is delivered")).toBeInTheDocument();
    expect(screen.queryByText("tester@example.org")).not.toBeInTheDocument();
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
