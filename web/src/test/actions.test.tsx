import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { afterEach, describe, expect, it, vi } from "vitest";
import { DispatchActions } from "@/components/DispatchActions";
import { canSend } from "@/lib/status";
import type { Dispatch } from "@/lib/types";

function dispatch(over: Partial<Dispatch> = {}): Dispatch {
  return {
    dispatchId: "11111111-1111-1111-1111-111111111111",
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
    ...over,
  };
}

function show(d: Dispatch, onNotice = vi.fn()) {
  const client = new QueryClient({ defaultOptions: { mutations: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <DispatchActions dispatch={d} onNotice={onNotice} />
    </QueryClientProvider>,
  );
  return onNotice;
}

function answer(status: number, body: unknown) {
  const fetchMock = vi.fn().mockResolvedValue(
    new Response(JSON.stringify(body), {
      status,
      headers: { "content-type": "application/json" },
    }),
  );
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

afterEach(() => vi.unstubAllGlobals());

describe("canSend", () => {
  it("is false for a dispatch that was never sealed, was cancelled, or has lost its bodies", () => {
    expect(canSend({ state: "completed", sweptAt: null })).toBe(true);
    expect(canSend({ state: "held", sweptAt: null })).toBe(true);
    expect(canSend({ state: "open", sweptAt: null })).toBe(false);
    expect(canSend({ state: "cancelled", sweptAt: null })).toBe(false);
    expect(canSend({ state: "completed", sweptAt: "2026-11-23T10:00:00Z" })).toBe(false);
  });
});

describe("DispatchActions", () => {
  it("offers what the dispatch's state allows", () => {
    show(dispatch({ state: "ready" }));
    expect(screen.getByRole("button", { name: "Hold" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Cancel dispatch" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Release" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Send failures again" })).not.toBeInTheDocument();
  });

  it("offers nothing for a cancelled dispatch, even one with failures", () => {
    show(dispatch({ state: "cancelled", deliveries: { failed: 2, cancelled: 1 } }));
    expect(screen.queryAllByRole("button")).toHaveLength(0);
  });

  it("offers to send failures again once a dispatch has some", () => {
    show(dispatch({ state: "completed", deliveries: { queued: 2, rejected: 1 } }));
    expect(screen.getByRole("button", { name: "Send failures again" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Cancel dispatch" })).not.toBeInTheDocument();
  });

  it("asks before cancelling, and says how many recipients are stopped", async () => {
    const cancelled = dispatch({ state: "cancelled", deliveries: { cancelled: 3 } });
    const fetchMock = answer(200, cancelled);
    const onNotice = show(dispatch());

    fireEvent.click(screen.getByRole("button", { name: "Cancel dispatch" }));

    expect(fetchMock).not.toHaveBeenCalled();
    expect(screen.getByRole("dialog")).toHaveTextContent(
      "3 recipients still waiting will never be sent this message.",
    );

    fireEvent.click(screen.getAllByRole("button", { name: "Cancel dispatch" }).at(-1)!);

    await waitFor(() => expect(onNotice).toHaveBeenCalledWith({ text: "Dispatch cancelled" }));

    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe("/api/operator/dispatches/11111111-1111-1111-1111-111111111111/cancel");
    expect(init.method).toBe("POST");
    expect(new Headers(init.headers).get("X-Clip-Request")).toBe("1");
  });

  it("keeps the dialog open and shows the reason when the API refuses", async () => {
    answer(409, {
      title: "The dispatch cannot be changed.",
      detail: "The dispatch is completed, and a completed dispatch cannot be released.",
    });
    const onNotice = show(dispatch({ state: "held" }));

    fireEvent.click(screen.getByRole("button", { name: "Release" }));
    fireEvent.click(screen.getAllByRole("button", { name: "Release" }).at(-1)!);

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "a completed dispatch cannot be released",
    );
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(onNotice).not.toHaveBeenCalled();
  });

  it("holds without asking", async () => {
    const fetchMock = answer(200, dispatch({ state: "held" }));
    const onNotice = show(dispatch());

    fireEvent.click(screen.getByRole("button", { name: "Hold" }));

    await waitFor(() => expect(onNotice).toHaveBeenCalledWith({ text: "Dispatch held" }));
    expect(fetchMock.mock.calls[0][0]).toBe(
      "/api/operator/dispatches/11111111-1111-1111-1111-111111111111/hold",
    );
  });

  it("says so when a retry finds nothing that qualifies", async () => {
    const d = dispatch({ state: "completed", deliveries: { failed: 1 } });
    answer(200, { retried: 0, dispatch: d });
    const onNotice = show(d);

    fireEvent.click(screen.getByRole("button", { name: "Send failures again" }));
    fireEvent.click(screen.getByRole("button", { name: "Send again" }));

    await waitFor(() => expect(onNotice).toHaveBeenCalled());
    expect(onNotice.mock.calls[0][0].text).toMatch(/^Nothing to send again\./);
  });
});
