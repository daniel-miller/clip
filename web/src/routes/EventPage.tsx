import { Link, useParams } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { Card } from "@/components/ui/card";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import { BackLink } from "@/components/BackLink";
import { GroupCard } from "@/components/GroupCard";
import { PageFailed, PageSkeleton, RecordNotFound } from "@/components/PageState";
import { SystemIdentifiers } from "@/components/SystemIdentifiers";
import { api, isNotFound } from "@/lib/api";
import { formatAbsolute, formatRelative } from "@/lib/dates";
import { eventTypeText } from "@/lib/status";
import type { ReportedEvent } from "@/lib/types";

/** A value that is not there, said quietly so it does not read as data. */
function Absent({ children }: { children: React.ReactNode }) {
  return <span className="text-muted-foreground font-normal">{children}</span>;
}

/** The payload set out for reading. What cannot be parsed is shown as it came. */
function pretty(payload: string): string {
  try {
    return JSON.stringify(JSON.parse(payload), null, 2);
  } catch {
    return payload;
  }
}

const back = <BackLink to="/events">Events</BackLink>;

export function EventPage() {
  const { eventId = "" } = useParams();

  const event = useQuery({
    queryKey: ["reported-event", eventId],
    queryFn: () => api<ReportedEvent>(`/operator/events/${eventId}`),
  });

  if (event.isPending)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        <PageSkeleton />
      </PageContainer>
    );

  if (event.isError)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        {isNotFound(event.error) ? (
          <RecordNotFound title="Event not found" back={back}>
            No event has the id <span className="font-mono">{eventId}</span>, or it is about mail
            you don't manage.
          </RecordNotFound>
        ) : (
          <PageFailed
            title="Couldn't load the event"
            back={back}
            error={event.error}
            onRetry={() => void event.refetch()}
          />
        )}
      </PageContainer>
    );

  const e = event.data;

  return (
    <PageContainer width="full" className="max-w-[1100px]">
      <div className="space-y-1.5">
        {back}
        <PageHeader
          title={
            <span className="flex flex-wrap items-center gap-2">
              {e.recipient ?? "No recipient"}
              <Badge variant="outline">{eventTypeText(e)}</Badge>
            </span>
          }
          subtitle={`Reported by ${e.courier} · ${formatAbsolute(e.occurredAt)}`}
        />
      </div>

      <div className="grid items-start gap-4 lg:grid-cols-2">
        <GroupCard
          title="Event details"
          fields={[
            { label: "Type", value: e.type },
            { label: "Severity", value: e.severity ?? <Absent>none</Absent> },
            {
              label: "Code",
              value: e.code ? <span className="font-mono">{e.code}</span> : <Absent>none</Absent>,
            },
            {
              label: "Reason",
              // A mail server's answer can be one long unbroken token, which would run out of the card.
              value: e.reason ? (
                <span className="[overflow-wrap:anywhere]">{e.reason}</span>
              ) : (
                <Absent>none given</Absent>
              ),
            },
            {
              label: "Happened",
              value: formatAbsolute(e.occurredAt),
              sub: formatRelative(e.occurredAt),
            },
            {
              label: "Received by Clip",
              value: formatAbsolute(e.receivedAt),
              sub: formatRelative(e.receivedAt),
            },
          ]}
        />

        <GroupCard
          title="Message"
          fields={[
            { label: "Recipient", value: e.recipient ?? <Absent>none</Absent> },
            {
              label: "Dispatch",
              value: e.dispatchId ? (
                <Link to={`/dispatches/${e.dispatchId}`} className="text-link hover:underline">
                  {e.dispatchLabel ?? e.dispatchId}
                </Link>
              ) : (
                <Absent>none</Absent>
              ),
            },
            { label: "Client", value: e.clientName ?? <Absent>none</Absent> },
          ]}
          note={
            e.deliveryId
              ? undefined
              : "This event matched no delivery here, so its mail was not sent through this Clip."
          }
        />
      </div>

      <GroupCard
        title="Origin"
        fields={[
          { label: "Courier", value: e.courier },
          {
            label: "Account",
            value:
              e.accountName ??
              (e.account ? (
                <span className="font-mono">{e.account}</span>
              ) : (
                <Absent>not named</Absent>
              )),
            sub: e.accountName && e.account ? e.account : undefined,
          },
          {
            label: "Sending domain",
            value: e.domain ? (
              <span className="font-mono">{e.domain}</span>
            ) : (
              <Absent>not named</Absent>
            ),
          },
          {
            label: "Queue",
            value: e.queue ? (
              <span className="font-mono">{e.queue}</span>
            ) : (
              <Absent>not named</Absent>
            ),
          },
          {
            label: "Sent with",
            value: e.credential ? (
              <span className="font-mono [overflow-wrap:anywhere]">{e.credential}</span>
            ) : (
              <Absent>not named</Absent>
            ),
          },
        ]}
      />

      <Card className="overflow-hidden">
        <div className="border-border bg-muted/30 border-b px-4 py-2.5">
          <h3 className="lm-eyebrow">Payload</h3>
        </div>
        {e.payload ? (
          <pre className="max-h-[40rem] overflow-auto p-4 font-mono text-xs">
            {pretty(e.payload)}
          </pre>
        ) : (
          <p className="text-muted-foreground p-4 text-sm">
            What the courier sent has been removed to save space
          </p>
        )}
      </Card>

      <SystemIdentifiers
        ids={[
          { label: "Event", value: e.eventId },
          ...(e.deliveryId ? [{ label: "Delivery", value: e.deliveryId }] : []),
          ...(e.dispatchId ? [{ label: "Dispatch", value: e.dispatchId }] : []),
          ...(e.courierMessageId ? [{ label: "Courier message", value: e.courierMessageId }] : []),
        ]}
      />
    </PageContainer>
  );
}
