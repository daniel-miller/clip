import { reasonText, type DeliveryReason } from "@/lib/reasons";

/** Why a message was sent or shredded, with the entry or tag it turned on in monospace. */
export function ReasonLine({ reason }: { reason: DeliveryReason }) {
  const text = reasonText(reason);
  if (!text) return null;

  return (
    <span>
      {text.before}
      {text.token && <span className="font-mono text-[0.92em] break-words">{text.token}</span>}
      {text.after}
    </span>
  );
}
