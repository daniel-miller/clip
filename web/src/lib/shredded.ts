import { NOT_RECORDED } from "@/lib/reasons";
import type { ShreddedMessage } from "@/lib/types";

/**
 * Picking and grouping shredded mail. The shredder keeps few enough messages that the page has
 * all of them, so this happens in the browser and not in the API.
 */

export type ShreddedPeriod = "today" | "7d" | "30d" | "all";

export interface ShreddedFilters {
  /** Text in the subject or in any recipient's address. */
  search: string;
  /** A reason's code, NOT_RECORDED, or blank for any. */
  reason: string;
  /** An app's handle, or blank for any. */
  app: string;
  period: ShreddedPeriod;
}

/** The first moment of a period in the reader's own zone. Today counts as one of its days. */
export function periodStart(period: ShreddedPeriod, now: Date): Date | null {
  if (period === "all") return null;
  const daysBack = { today: 0, "7d": 6, "30d": 29 }[period];

  return new Date(now.getFullYear(), now.getMonth(), now.getDate() - daysBack);
}

/** Everyone the message was for, copies included. */
export function recipients(message: ShreddedMessage): string[] {
  return [...(message.to ? [message.to] : []), ...message.cc, ...message.bcc];
}

export function pick(
  messages: ShreddedMessage[],
  { search, reason, app, period }: ShreddedFilters,
  now: Date,
): ShreddedMessage[] {
  const needle = search.trim().toLowerCase();
  const since = periodStart(period, now);

  return messages.filter(
    (m) =>
      (!reason || (m.reason ?? NOT_RECORDED) === reason) &&
      (!app || m.client === app) &&
      (!since || new Date(m.writtenAt) >= since) &&
      (!needle ||
        [m.subject ?? "", ...recipients(m)].some((text) => text.toLowerCase().includes(needle))),
  );
}

/**
 * The messages gathered by dispatch, each group where its first message was. A message of no known
 * dispatch stays on its own: going by the subject instead would merge two dispatches that share one.
 */
export function byDispatch(messages: ShreddedMessage[]): ShreddedMessage[][] {
  const groups = new Map<string, ShreddedMessage[]>();

  for (const message of messages) {
    const key = message.dispatchId ?? message.name;
    const group = groups.get(key);
    if (group) group.push(message);
    else groups.set(key, [message]);
  }

  return [...groups.values()];
}

export function countDispatches(messages: ShreddedMessage[]): number {
  return new Set(messages.flatMap((m) => m.dispatchId ?? [])).size;
}
