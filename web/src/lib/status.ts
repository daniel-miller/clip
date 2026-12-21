import { formatDuration } from "./dates";
import type { Dashboard, DeliveryStatus, Dispatch, DispatchState } from "./types";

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
    meaning: "Not sent, because this environment limits who its mail reaches.",
  },
};

/** A number with thousands separators. */
/** The address in `operator/ana@example.org`, as a change records who made it. */
export function who(changedBy: string): string {
  return changedBy.replace(/^operator\//, "");
}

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

/**
 * How long a message may sit due before the dashboard says the mail is behind. A running worker
 * picks up a due message within seconds, so five minutes is a stall rather than a busy moment.
 */
export const BEHIND_AFTER_MS = 5 * 60 * 1000;

/**
 * Whether mail is moving, in one word. The first that holds wins. The age of the oldest due message
 * is measured against the server's clock, not the browser's, so a laptop's clock cannot make the
 * mail look behind.
 */
export function flowOf(dashboard: Pick<Dashboard, "asOf" | "oldestDueAt" | "waiting">): {
  label: string;
  tone: Tone;
  /** A Font Awesome icon name, so the state is never told by colour alone. */
  icon: string;
  meaning: string;
  /** How long the oldest due message has been due, in milliseconds. Null when none is due. */
  dueForMs: number | null;
  behind: boolean;
} {
  const dueForMs = dashboard.oldestDueAt
    ? Math.max(0, new Date(dashboard.asOf).getTime() - new Date(dashboard.oldestDueAt).getTime())
    : null;

  if (dueForMs !== null && dueForMs > BEHIND_AFTER_MS)
    return {
      label: "Behind",
      tone: "destructive",
      icon: "fa-triangle-exclamation",
      meaning: `A message has been due for ${formatDuration(dueForMs)} and has not been sent`,
      dueForMs,
      behind: true,
    };

  if (dueForMs !== null)
    return {
      label: "Sending",
      tone: "default",
      icon: "fa-paper-plane",
      meaning: "Messages are due and going out",
      dueForMs,
      behind: false,
    };

  if (dashboard.waiting > 0)
    return {
      label: "Scheduled",
      tone: "outline",
      icon: "fa-clock",
      meaning: "Messages are waiting for a later send time or a retry",
      dueForMs,
      behind: false,
    };

  return {
    label: "All sent",
    tone: "success",
    icon: "fa-check",
    meaning: "Nothing is waiting to be sent",
    dueForMs,
    behind: false,
  };
}

/** An event's type as it is shown: with its severity when it has one. */
export function eventTypeText(event: { type: string; severity: string | null }): string {
  return event.severity ? `${event.type}, ${event.severity}` : event.type;
}
