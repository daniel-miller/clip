import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ActiveCourierChoice } from "@/components/ActiveCourierChoice";
import type { ActiveCourier } from "@/lib/types";

afterEach(() => vi.unstubAllGlobals());

const sending: ActiveCourier = {
  active: "mailgun",
  configured: "mailgun",
  changedBy: null,
  changedAt: null,
  choices: ["mailgun", "shredder"],
};

const shredded: ActiveCourier = {
  ...sending,
  active: "shredder",
  changedBy: "operator/ana@example.org",
  changedAt: "2026-12-15T16:30:00Z",
};

function json(body: unknown) {
  return new Response(JSON.stringify(body), {
    status: 200,
    headers: { "content-type": "application/json" },
  });
}

/** Answers the courier choice with `body`, and a change with `after`. */
function serve(body: ActiveCourier, after: ActiveCourier = body) {
  const fetch = vi.fn(async (_input: string, init?: RequestInit) =>
    json((init?.method ?? "GET") === "GET" ? body : after),
  );
  vi.stubGlobal("fetch", fetch);
  return fetch;
}

function show() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={queryClient}>
      <ActiveCourierChoice environment="Live" />
    </QueryClientProvider>,
  );
}

describe("ActiveCourierChoice", () => {
  it("switches to the shredder only once it is confirmed", async () => {
    const fetch = serve(sending, shredded);
    const user = userEvent.setup();
    show();

    await user.click(await screen.findByRole("combobox", { name: "Active courier" }));
    await user.click(await screen.findByRole("option", { name: "shredder" }));

    expect(await screen.findByText("Switch to the shredder?")).toBeInTheDocument();
    expect(fetch).toHaveBeenCalledTimes(1);

    await user.click(screen.getByRole("button", { name: "Switch to the shredder" }));

    await waitFor(() =>
      expect(fetch).toHaveBeenCalledWith(
        "/api/operator/couriers/active",
        expect.objectContaining({ method: "PUT", body: JSON.stringify({ courier: "shredder" }) }),
      ),
    );
    expect(await screen.findByText(/Chosen by ana@example\.org at 2026-12-15/)).toBeInTheDocument();
  });

  it("goes back to configuration's courier by removing the choice", async () => {
    const fetch = serve(shredded, sending);
    const user = userEvent.setup();
    show();

    await user.click(await screen.findByRole("combobox", { name: "Active courier" }));
    await user.click(await screen.findByRole("option", { name: "mailgun (configured)" }));
    await user.click(await screen.findByRole("button", { name: "Switch back to mailgun" }));

    await waitFor(() =>
      expect(fetch).toHaveBeenCalledWith(
        "/api/operator/couriers/active",
        expect.objectContaining({ method: "DELETE" }),
      ),
    );
    await waitFor(() => expect(screen.queryByText(/Chosen by/)).not.toBeInTheDocument());
  });

  it("offers nothing to switch to where configuration shreds", async () => {
    serve({ ...sending, active: "shredder", configured: "shredder", choices: ["shredder"] });
    show();

    expect(await screen.findByRole("combobox", { name: "Active courier" })).toBeDisabled();
    expect(screen.getByText("Sending mail takes a configuration change")).toBeInTheDocument();
  });
});
