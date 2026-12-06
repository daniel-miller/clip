import type { DeliveryStatus, Dispatch, DispatchState } from "./types";

export type Tone = "default" | "secondary" | "outline" | "success" | "warning" | "destructive";

/** What each dispatch state means, in the words an operator would use. */
export const stateText: Record<DispatchState, { label: string; tone: Tone; meaning: string }> = {
  open: {
    label: "Open",
    tone: "outline",
    meaning: "Still being filled by its client. Nothing is sent until it is sealed.",
  },
  ready: {
    label: "Ready",
    tone: "default",
    meaning: "Sealed, and waiting for its time or being sent.",
  },
  held: { label: "Held", tone: "warning", meaning: "Paused. Nothing more of it is sent." },
  completed: {
    label: "Completed",
    tone: "success",
    meaning: "Every delivery has been handed to the courier or given an outcome.",
  },
  cancelled: {
    label: "Cancelled",
    tone: "secondary",
    meaning: "Stopped. Deliveries not yet sent never will be.",
  },
};

export const statusText: Record<DeliveryStatus, { label: string; tone: Tone; meaning: string }> = {
  pending: { label: "Pending", tone: "outline", meaning: "Waiting to be sent or tried again." },
  sending: { label: "Sending", tone: "outline", meaning: "In a worker's hands right now." },
  queued: {
    label: "Queued",
    tone: "default",
    meaning: "The courier accepted it and has not yet said what became of it.",
  },
  delivered: {
    label: "Delivered",
    tone: "success",
    meaning: "The courier reports that it arrived.",
  },
  failed: {
    label: "Failed",
    tone: "destructive",
    meaning: "It did not arrive: it bounced, or Clip gave up trying to reach the courier.",
  },
  rejected: {
    label: "Rejected",
    tone: "destructive",
    meaning: "The courier refused the message itself.",
  },
  cancelled: { label: "Cancelled", tone: "secondary", meaning: "Stopped before it was sent." },
  shredded: {
    label: "Shredded",
    tone: "secondary",
    meaning: "Accepted by the courier that does not send. No mail left Clip.",
  },
};

/** A number with thousands separators. */
export function count(n: number): string {
  return n.toLocaleString("en-CA");
}

export function plural(n: number, one: string, many: string): string {
  return `${count(n)} ${n === 1 ? one : many}`;
}

/**
 * Whether anything of this dispatch can still be sent, which is what sending again needs: a
 * dispatch that was sealed and not cancelled, with its message bodies still kept.
 */
export function canSend(dispatch: Pick<Dispatch, "state" | "sweptAt">): boolean {
  return dispatch.state !== "open" && dispatch.state !== "cancelled" && dispatch.sweptAt === null;
}
