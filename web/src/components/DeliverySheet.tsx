import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { CopyableId } from "@/components/ui/copyable-id";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import { ConfirmDialog } from "@/components/ConfirmDialog";
import { MessageFrame } from "@/components/MessageFrame";
import { Fact, PageError, PageLoading } from "@/components/PageState";
import { ReasonLine } from "@/components/ReasonLine";
import { StatusBadge } from "@/components/StatusBadge";
import { api, post } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import type { CourierEvent, Delivery, Message } from "@/lib/types";

function named(name: string | null, address: string): string {
  return name ? `${name} <${address}>` : address;
}

function MessageSection({ deliveryId }: { deliveryId: string }) {
  const message = useQuery({
    queryKey: ["message", deliveryId],
    queryFn: () => api<Message>(`/operator/deliveries/${deliveryId}/message`),
  });

  if (message.isPending) return <PageLoading rows={3} />;
  if (message.isError)
    return <PageError error={message.error} onRetry={() => void message.refetch()} />;

  const m = message.data;

  return (
    <div className="space-y-3">
      <dl className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        <Fact label="From">{named(m.fromName, m.fromAddress)}</Fact>
        <Fact label="To">{named(m.toName, m.toAddress)}</Fact>
        {m.replyTo && <Fact label="Reply to">{m.replyTo}</Fact>}
        {m.cc.length > 0 && <Fact label="Cc">{m.cc.join(", ")}</Fact>}
        {m.bcc.length > 0 && <Fact label="Bcc">{m.bcc.join(", ")}</Fact>}
        <div className="sm:col-span-2">
          <Fact label="Subject">{m.subject ?? "None"}</Fact>
        </div>
      </dl>

      {m.html ? (
        <MessageFrame html={m.html} title={`Message to ${m.toAddress}`} />
      ) : m.text ? (
        <pre className="border-border bg-muted max-h-[28rem] overflow-auto rounded-lg border p-3 text-sm whitespace-pre-wrap">
          {m.text}
        </pre>
      ) : (
        <p className="text-muted-foreground text-sm">
          {m.sweptAt
            ? `The body was removed on ${formatAbsolute(m.sweptAt)} to save space.`
            : "This message has no body."}
        </p>
      )}
    </div>
  );
}

function EventsSection({ deliveryId }: { deliveryId: string }) {
  const events = useQuery({
    queryKey: ["events", deliveryId],
    queryFn: () => api<CourierEvent[]>(`/operator/deliveries/${deliveryId}/events`),
  });

  if (events.isPending) return <PageLoading rows={2} />;
  if (events.isError)
    return <PageError error={events.error} onRetry={() => void events.refetch()} />;

  if (events.data.length === 0)
    return <p className="text-muted-foreground text-sm">The courier has reported nothing yet</p>;

  return (
    <ol className="space-y-3">
      {events.data.map((event, i) => (
        <li key={i} className="border-border border-l-2 pl-3">
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant="outline">
              {event.severity ? `${event.type}, ${event.severity}` : event.type}
            </Badge>
            <span className="text-muted-foreground font-mono text-xs">
              {formatAbsolute(event.occurredAt)}
            </span>
          </div>
          {(event.code || event.reason) && (
            <p className="mt-1 text-sm">
              {event.code && <span className="font-mono">{event.code} </span>}
              {event.reason}
            </p>
          )}
          {event.recipient && (
            <p className="text-muted-foreground text-xs">About {event.recipient}</p>
          )}
        </li>
      ))}
    </ol>
  );
}

/**
 * What an operator can do to one recipient: stop mail that is still waiting, or send again
 * mail that did not arrive. Both are asked about first.
 */
function DeliveryActions({
  delivery,
  canSend,
  onChanged,
}: {
  delivery: Delivery;
  canSend: boolean;
  onChanged: (delivery: Delivery) => void;
}) {
  const queryClient = useQueryClient();
  const [asking, setAsking] = useState<"cancel" | "retry" | null>(null);

  const change = useMutation({
    mutationFn: (action: "cancel" | "retry") =>
      post<Delivery>(`/operator/deliveries/${delivery.deliveryId}/${action}`),
    onSuccess: (next) => {
      setAsking(null);
      void queryClient.invalidateQueries({ queryKey: ["events", delivery.deliveryId] });
      onChanged(next);
    },
  });

  const waiting = delivery.status === "pending";
  const unsent = canSend && (delivery.status === "failed" || delivery.status === "rejected");

  if (!waiting && !unsent) return null;

  function ask(action: "cancel" | "retry") {
    change.reset();
    setAsking(action);
  }

  const dialog = {
    open: asking !== null,
    pending: change.isPending,
    error: change.error,
    onClose: () => setAsking(null),
    onConfirm: () => asking && change.mutate(asking),
  };

  return (
    <div className="flex flex-wrap gap-2">
      {unsent && (
        <Button variant="outline" onClick={() => ask("retry")}>
          <i className="fa-sharp fa-regular fa-rotate-right" aria-hidden="true" />
          Send again
        </Button>
      )}

      {waiting && (
        <Button variant="outline" className="text-danger" onClick={() => ask("cancel")}>
          <i className="fa-sharp fa-regular fa-ban" aria-hidden="true" />
          Cancel delivery
        </Button>
      )}

      {asking === "retry" && (
        <ConfirmDialog {...dialog} title="Send this message again?" confirm="Send again">
          <p>
            {delivery.sentAt
              ? `The courier accepted this message once, and it did not arrive. It is sent to ${delivery.address} a second time.`
              : `${delivery.address} goes back in the queue and is tried again from the start.`}
          </p>
        </ConfirmDialog>
      )}

      {asking === "cancel" && (
        <ConfirmDialog
          {...dialog}
          title="Cancel this delivery?"
          confirm="Cancel delivery"
          dismiss="Keep delivery"
          destructive
        >
          <p>{delivery.address} will never be sent this message. This cannot be undone.</p>
        </ConfirmDialog>
      )}
    </div>
  );
}

/** One delivery in full: what happened to it, what the courier said, and the message itself. */
export function DeliverySheet({
  delivery,
  canSend,
  onChanged,
  onClose,
}: {
  delivery: Delivery | null;
  /** Whether the dispatch can still send anything. A cancelled or swept one cannot. */
  canSend: boolean;
  onChanged: (delivery: Delivery) => void;
  onClose: () => void;
}) {
  return (
    <Sheet open={delivery !== null} onOpenChange={(open) => !open && onClose()}>
      <SheetContent className="w-full overflow-y-auto sm:max-w-2xl">
        {delivery && (
          <div className="space-y-6">
            <SheetHeader>
              <SheetTitle>{delivery.address}</SheetTitle>
              <SheetDescription>One recipient of this dispatch</SheetDescription>
            </SheetHeader>

            <dl className="grid grid-cols-2 gap-3">
              <Fact label="Status">
                <StatusBadge status={delivery.status} />
              </Fact>
              <Fact label="Attempts">
                <span className="font-mono">{delivery.attempts}</span>
              </Fact>
              <Fact label="Accepted by the courier">
                <span className="font-mono text-xs">
                  {delivery.sentAt ? formatAbsolute(delivery.sentAt) : "Not yet"}
                </span>
              </Fact>
              <Fact label="Outcome reported">
                <span className="font-mono text-xs">
                  {delivery.settledAt ? formatAbsolute(delivery.settledAt) : "Not yet"}
                </span>
              </Fact>
              {delivery.reason && (
                <div className="col-span-2">
                  <Fact
                    label={
                      delivery.status === "shredded" ? "Why it was shredded" : "Why it was sent"
                    }
                  >
                    <ReasonLine reason={{ code: delivery.reason, detail: delivery.reasonDetail }} />
                  </Fact>
                </div>
              )}
              {delivery.removedCopies.length > 0 && (
                <div className="col-span-2">
                  <Fact label="Copies not sent">
                    {delivery.removedCopies.join(", ")}
                    <span className="text-muted-foreground block text-xs">
                      Not on the allowed list, so left out of the message
                    </span>
                  </Fact>
                </div>
              )}
              {delivery.error && (
                <div className="col-span-2">
                  <Fact label="Error">
                    <span className="text-danger">{delivery.error}</span>
                  </Fact>
                </div>
              )}
            </dl>

            <DeliveryActions delivery={delivery} canSend={canSend} onChanged={onChanged} />

            <div className="flex flex-col gap-1">
              <CopyableId label="Delivery" value={delivery.deliveryId} />
              {delivery.courierMessageId && (
                <CopyableId label="Courier message" value={delivery.courierMessageId} />
              )}
            </div>

            <section className="space-y-2">
              <h2 className="text-sm font-semibold">Courier events</h2>
              <EventsSection deliveryId={delivery.deliveryId} />
            </section>

            <section className="space-y-2">
              <h2 className="text-sm font-semibold">Message</h2>
              <MessageSection deliveryId={delivery.deliveryId} />
            </section>
          </div>
        )}
      </SheetContent>
    </Sheet>
  );
}
