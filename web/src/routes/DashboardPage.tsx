import { useState } from "react";
import { Link } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { MetricCard } from "@/components/MetricCard";
import { PageError, PageLoading } from "@/components/PageState";
import {
  GridBody,
  GridHeader,
  GridRow,
  GridScroller,
  type GridColumn,
} from "@/components/SearchPage";
import { StatusCounts } from "@/components/StatusBadge";
import { Badge } from "@/components/ui/badge";
import { Card } from "@/components/ui/card";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import { useSession } from "@/hooks/useSession";
import { api, withQuery } from "@/lib/api";
import { cn } from "@/lib/cn";
import { formatAbsolute, formatRelative, formatTime } from "@/lib/dates";
import { count, flowOf, stateText, statusText } from "@/lib/status";
import type { Client, Couriers, Dashboard } from "@/lib/types";

/** The windows offered. The API takes any number of days up to 90. */
const windows = [
  { days: 1, label: "24 hours" },
  { days: 7, label: "7 days" },
  { days: 30, label: "30 days" },
] as const;

const COLUMNS: GridColumn[] = [
  { key: "client", label: "Client" },
  { key: "dispatches", label: "Dispatches", align: "end", width: "120px" },
  { key: "messages", label: "Messages", align: "end", width: "120px" },
  { key: "outcomes", label: "What became of them", width: "300px" },
  { key: "last", label: "Last submitted", width: "200px" },
];

function WindowSelector({ value, onChange }: { value: number; onChange: (days: number) => void }) {
  return (
    <div
      role="group"
      aria-label="Window"
      className="border-border inline-flex overflow-hidden rounded-lg border text-sm"
    >
      {windows.map((w) => (
        <button
          key={w.days}
          type="button"
          aria-pressed={value === w.days}
          onClick={() => onChange(w.days)}
          className={cn(
            "px-3 py-1.5",
            value === w.days
              ? "bg-primary text-primary-foreground"
              : "text-muted-foreground hover:bg-muted hover:text-foreground",
          )}
        >
          {w.label}
        </button>
      ))}
    </div>
  );
}

function FlowCard({ dashboard, couriers }: { dashboard: Dashboard; couriers?: Couriers }) {
  const flow = flowOf(dashboard);

  return (
    <Card className="p-5">
      <h2 className="lm-eyebrow mb-2">Mail flow</h2>
      <div className="flex flex-wrap items-center gap-2">
        <Badge variant={flow.tone}>{flow.label}</Badge>
        <span className="text-muted-foreground text-sm">{flow.meaning}</span>
      </div>

      <dl className="mt-4 grid gap-x-8 gap-y-3 text-sm sm:grid-cols-3">
        <div>
          <dt className="text-muted-foreground">Last message sent</dt>
          <dd
            className="font-medium"
            title={dashboard.lastSentAt ? formatAbsolute(dashboard.lastSentAt) : undefined}
          >
            {dashboard.lastSentAt ? formatRelative(dashboard.lastSentAt) : "Never"}
          </dd>
        </div>
        <div>
          <dt className="text-muted-foreground">Oldest message due</dt>
          <dd
            className="font-medium"
            title={dashboard.oldestDueAt ? formatAbsolute(dashboard.oldestDueAt) : undefined}
          >
            {dashboard.oldestDueAt ? `Due ${formatRelative(dashboard.oldestDueAt)}` : "Nothing due"}
          </dd>
        </div>
        {/* Only an operator is told the couriers, so only an operator sees this line. */}
        {couriers && (
          <div>
            <dt className="text-muted-foreground">Courier</dt>
            <dd>
              <Link to="/couriers" className="text-link font-mono hover:underline">
                {couriers.active}
              </Link>
            </dd>
          </div>
        )}
      </dl>

      <p className="text-muted-foreground/70 mt-4 text-xs">
        As of {formatTime(dashboard.asOf)} · refreshed every 30 seconds
      </p>
    </Card>
  );
}

function ClientsCard({ dashboard, span }: { dashboard: Dashboard; span: string }) {
  return (
    <Card className="overflow-hidden">
      <div className="border-border border-b px-4 py-3">
        <h2 className="font-semibold">Clients with mail in the last {span}</h2>
      </div>

      {dashboard.clients.length === 0 ? (
        <p className="text-muted-foreground p-8 text-center text-sm">
          No mail was submitted in the last {span}
        </p>
      ) : (
        <GridScroller minWidth={840}>
          <GridHeader columns={COLUMNS} />
          <GridBody>
            {dashboard.clients.map((client) => (
              <GridRow key={client.handle}>
                <div className="min-w-0">
                  <Link
                    to={`/dispatches?client=${encodeURIComponent(client.handle)}`}
                    className="text-link block truncate font-medium hover:underline"
                  >
                    {client.name}
                  </Link>
                  <div className="text-muted-foreground truncate font-mono text-xs">
                    {client.handle}
                  </div>
                </div>
                <div className="text-right font-mono">{count(client.dispatches)}</div>
                <div className="text-right font-mono">{count(client.messages)}</div>
                <StatusCounts counts={client.deliveries} />
                <div>
                  <span className="block font-mono text-xs whitespace-nowrap">
                    {formatAbsolute(client.lastSubmittedAt)}
                  </span>
                  <span className="text-muted-foreground block text-xs">
                    {formatRelative(client.lastSubmittedAt)}
                  </span>
                </div>
              </GridRow>
            ))}
          </GridBody>
        </GridScroller>
      )}
    </Card>
  );
}

/**
 * The home page. The top row counts the mail submitted in the window and what became of it; the
 * second row is true now, whatever the window. A card with a number that needs following up links
 * to the list it was counted from.
 */
export function DashboardPage() {
  const [days, setDays] = useState<number>(1);
  const isOperator = useSession().data?.isOperator ?? false;

  const dashboard = useQuery({
    queryKey: ["dashboard", days],
    queryFn: () => api<Dashboard>(withQuery("/operator/dashboard", { days })),
    // The last window's numbers stay up while the next one loads, so the cards do not blank.
    placeholderData: keepPreviousData,
    refetchInterval: 30_000,
  });

  // The same request the dispatch list makes, so the two pages share one answer.
  const clients = useQuery({
    queryKey: ["clients"],
    queryFn: () => api<Client[]>("/operator/clients"),
  });

  const couriers = useQuery({
    queryKey: ["couriers"],
    queryFn: () => api<Couriers>("/operator/couriers"),
    enabled: isOperator,
  });

  const span = windows.find((w) => w.days === days)?.label ?? `${days} days`;
  const d = dashboard.data;
  const failed = d ? (d.deliveries.failed ?? 0) + (d.deliveries.rejected ?? 0) : undefined;

  return (
    <PageContainer width="wide">
      <PageHeader
        title="Dashboard"
        subtitle="Mail handed to Clip, and what became of it"
        actions={<WindowSelector value={days} onChange={setDays} />}
        restricted={[
          "An operator sees every client's mail.",
          "A manager sees only the mail of the clients they manage, and every number on this page counts those alone.",
          "Clip delivers what its clients hand over. A client's own records, such as a dispatch waiting for approval, stay with that client.",
        ]}
      />

      {dashboard.isError && (
        <PageError error={dashboard.error} onRetry={() => void dashboard.refetch()} />
      )}

      <section aria-labelledby="window-heading" className="space-y-3">
        <h2 id="window-heading" className="lm-eyebrow">
          Submitted in the last {span}
        </h2>
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <MetricCard
            label="Dispatches"
            value={d?.dispatches}
            to="/dispatches"
            hint="Dispatches clients submitted in this window, whatever has become of them since"
          />
          <MetricCard
            label="Messages"
            value={d?.messages}
            hint="One per recipient, in those dispatches"
          />
          <MetricCard
            label="Delivered"
            value={d ? (d.deliveries.delivered ?? 0) : undefined}
            hint={statusText.delivered.meaning}
          />
          <MetricCard
            label="Failed or rejected"
            value={failed}
            alarming
            hint="They bounced, or the courier refused them. Open a dispatch to send its failed messages again."
          />
        </div>
      </section>

      <section aria-labelledby="now-heading" className="space-y-3">
        <h2 id="now-heading" className="lm-eyebrow">
          Right now
        </h2>
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <MetricCard
            label="Waiting to send"
            value={d?.waiting}
            hint="Messages in sealed dispatches not yet handed to the courier, including any scheduled for later"
          />
          <MetricCard
            label="Held"
            value={d?.held}
            to="/dispatches?state=held"
            hint={stateText.held.meaning}
          />
          <MetricCard
            label="Open"
            value={d?.open}
            to="/dispatches?state=open"
            hint={stateText.open.meaning}
          />
          <MetricCard
            label="Clients"
            value={clients.data?.length}
            to="/clients"
            hint={
              isOperator ? "Every client that sends mail through Clip" : "The clients you manage"
            }
          />
        </div>
      </section>

      {d ? (
        <>
          <FlowCard dashboard={d} couriers={couriers.data} />
          <ClientsCard dashboard={d} span={span} />
        </>
      ) : (
        dashboard.isPending && <PageLoading rows={3} />
      )}
    </PageContainer>
  );
}
