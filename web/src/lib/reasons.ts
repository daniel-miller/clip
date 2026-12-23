/**
 * Why Clip sent or shredded a message, as the API records it. The codes are the API's own
 * (`DeliveryReason.cs`), and the wording is kept here.
 */
export interface DeliveryReason {
  code: string;
  /** What the reason turned on: an allow-list entry, a tag or a number of messages. */
  detail: string | null;
}

/** A sentence in parts, so the entry or tag it names can be set apart from the words. */
export interface ReasonText {
  before: string;
  /** The entry or tag, exactly as it is written in configuration or on the message. */
  token?: string;
  after?: string;
}

export function reasonText({ code, detail }: DeliveryReason): ReasonText | null {
  switch (code) {
    case "allowed-recipient":
      return { before: "Recipient is on the allowed list (", token: detail ?? "", after: ")" };
    case "always-delivered":
      return { before: "Mail tagged ", token: detail ?? "", after: " is always delivered" };
    case "not-allowed":
      return detail
        ? {
            before: "Recipient is not on the allowed list, and mail tagged ",
            token: detail,
            after: " is not always delivered",
          }
        : { before: "Recipient is not on the allowed list" };
    case "not-alone":
      return {
        before:
          "Recipient is not on the allowed list. Mail with this tag is always delivered only when " +
          `it has one recipient, and this has ${Number(detail).toLocaleString()}`,
      };
    case "shredder":
      return { before: "This environment was set to shred all mail" };
    case "shredder-test":
      return { before: "A courier test of the shredder, which sends nothing" };
    default:
      // A code from a newer API than this page: better nothing than a word nobody can read.
      return null;
  }
}

/** The word for a message shredded before reasons were kept. No code of the API's is spelled so. */
export const NOT_RECORDED = "none";

/** The reasons a message is shredded for, in few enough words for a badge and a filter. */
export const SHREDDED_REASONS = [
  { code: "shredder", label: "Shredder courier" },
  { code: "not-allowed", label: "Not on allow-list" },
  { code: "not-alone", label: "Tag needs one recipient" },
  { code: "shredder-test", label: "Courier test" },
  { code: NOT_RECORDED, label: "Not recorded" },
];

/** A code from a newer API than this page is shown as it came, so it can at least be asked about. */
export function shreddedLabel(code: string | null): string {
  const known = code ?? NOT_RECORDED;
  return SHREDDED_REASONS.find((r) => r.code === known)?.label ?? known;
}
