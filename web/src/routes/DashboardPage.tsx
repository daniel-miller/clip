import { useState } from "react";
import { Link } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { PageError, PageLoading } from "@/components/PageState";
import {
  GridBody,
  GridHeader,
  GridRow,
  GridScroller,
  type GridColumn,
} from "@/components/SearchPage";
import { StatCell } from "@/components/StatCell";
import { StatusCounts } from "@/components/StatusBadge";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import { useSession } from "@/hooks/useSession";
import { api, withQuery } from "@/lib/api";
import { cn } from "@/lib/cn";
import { formatAbsolute, formatDuration, formatRelative, formatTime } from "@/lib/dates";
import { BEHIND_AFTER_MS, count, flowOf, plural, stateText } from "@/lib/status";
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

/** The stall threshold in words, read from the constant so the page and the rule cannot drift. */
const BEHIND_AFTER = formatDuration(BEHIND_AFTER_MS);

/**
 * A share of the window's messages as a whole percentage. A part that is not nothing never reads
 * 0%, and a part that is not everything never reads 100%.
 */
function share(part: number, whole: number): string {
  if (whole <= 0) return "";
  const percent = (part / whole) * 100;

  if (percent > 0 && percent < 1) return "<1% of messages";
  if (percent > 99 && percent < 100) return ">99% of messages";
  return `${Math.round(percent)}% of messages`;
}

/**
 * The switch sits beside the figures it changes: the submitted counts and the clients under them,
 * and nothing else on the page.
 */
function WindowSelector({ value, onChange }: { value: number; onChange: (days: number) => void }) {
  return (
    <div role="group" aria-label="Period" className="bg-muted inline-flex rounded-lg p-[3px]">
      {windows.map((w) => (
        <button
          key={w.days}
          type="button"
          aria-pressed={value === w.days}
          onClick={() => onChange(w.days)}
          className={cn(
            "focus-visible:ring-primary rounded-md px-3 py-1 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-none",
            value === w.days
              ? "bg-card text-foreground-strong shadow-sm"
              : "text-muted-foreground hover:text-foreground",
          )}
        >
          {w.label}
        </button>
      ))}
    </div>
  );
}

/** "Last message sent 2026-11-30 14:12 ABT (2 weeks ago)": absolute first, for a screenshot. */
function lastSent(dashboard: Dashboard): string {
  return dashboard.lastSentAt
    ? `Last message sent ${formatAbsolute(dashboard.lastSentAt)} (${formatRelative(dashboard.lastSentAt)})`
    : "No message has been sent yet";
}

/**
 * Whether mail is moving, first on the page: the state in a word, what is true right now in four
 * figures, and when the figures were taken.
 */
function FlowCard({
  dashboard,
  failed,
  span,
  couriers,
}: {
  dashboard: Dashboard;
  /** Messages that failed or were rejected in the window. */
  failed: number;
  span: string;
  couriers?: Couriers;
}) {
  const flow = flowOf(dashboard);
  const { waiting, held } = dashboard;

  const troubles = [
    held > 0 && `${plural(held, "dispatch", "dispatches")} held`,
    failed > 0 && `${plural(failed, "message", "messages")} failed in the last ${span}`,
  ].filter(Boolean);

  const detail = [
    flow.behind && troubles.length > 0 && troubles.join(" and "),
    !flow.behind && waiting > 0 && `${plural(waiting, "message", "messages")} waiting`,
    !flow.behind &&
      flow.dueForMs !== null &&
      dashboard.oldestDueAt &&
      `oldest due ${formatRelative(dashboard.oldestDueAt)}`,
  ].filter(Boolean);

  const sentence = detail.length > 0 ? `${detail.join(", ")}. ` : "";

  return (
    <Card
      role="region"
      aria-label="Mail flow"
      className={cn("overflow-hidden", flow.behind && "border-danger/35 bg-danger/[0.04]")}
    >
      <div className="flex flex-wrap items-center gap-x-4 gap-y-3 p-4">
        <Badge variant={flow.tone} className="shrink-0 gap-1.5">
          <i className={`fa-sharp fa-regular ${flow.icon}`} aria-hidden="true" />
          {flow.label}
        </Badge>

        <div className="min-w-0 flex-1 basis-80">
          <p className="text-foreground-strong font-semibold">{flow.meaning}</p>
          <p className="text-muted-foreground text-sm">
            {sentence.charAt(0).toUpperCase() + sentence.slice(1)}
            {lastSent(dashboard)}
          </p>
        </div>

        {/* Held dispatches never send, so they do not make the flow behind. They still need
            somebody to look at them. */}
        {held > 0 &&
          (flow.behind ? (
            <Button asChild variant="outline" size="sm">
              <Link to="/dispatches?state=held">Review held dispatches</Link>
            </Button>
          ) : (
            <Link
              to="/dispatches?state=held"
              className="focus-visible:ring-primary rounded-badge focus-visible:ring-2 focus-visible:outline-none"
            >
              <Badge variant="warning" className="gap-1.5 hover:underline">
                <i className="fa-sharp fa-regular fa-circle-pause" aria-hidden="true" />
                {count(held)} held
              </Badge>
            </Link>
          ))}
      </div>

      {/* Every cell draws its own top and left hairline, and the grid is pulled a pixel up and left
          so the outer ones fall outside the band, however the cells wrap. */}
      <div className="border-border overflow-hidden border-t">
        <div className="[&>*]:border-border -mt-px -ml-px grid sm:grid-cols-2 lg:grid-cols-4 [&>*]:border-t [&>*]:border-l">
          <StatCell
            label="Waiting to send"
            value={waiting}
            note="Messages"
            to="/dispatches?state=ready"
            hint="Messages in sealed dispatches not yet handed to the courier, including any scheduled for later"
          />
          <StatCell
            label="Held dispatches"
            value={held}
            note={held > 0 ? "Paused, needs review" : "None paused"}
            to="/dispatches?state=held"
            hint={stateText.held.meaning}
            tone="warning"
          />
          <StatCell
            label="Open dispatches"
            value={dashboard.open}
            note="Still being filled"
            to="/dispatches?state=open"
            hint={stateText.open.meaning}
          />
          <StatCell
            label="Oldest message due"
            value={flow.dueForMs === null ? "Nothing due" : formatDuration(flow.dueForMs)}
            note={flow.behind ? `Behind: over ${BEHIND_AFTER}` : `Behind after ${BEHIND_AFTER}`}
            tone={flow.behind ? "warning" : undefined}
          />
        </div>
      </div>

      <div className="border-border bg-muted/40 text-muted-foreground flex flex-wrap gap-x-4 gap-y-1 border-t px-4 py-2 text-xs">
        <span>As of {formatTime(dashboard.asOf)} · refreshes every 30 seconds</span>
        {/* Only an operator is told the couriers, so only an operator sees this. */}
        {couriers && (
          <span>
            Courier:{" "}
            <Link to="/couriers" className="text-link font-mono hover:underline">
              {couriers.active}
            </Link>
          </span>
        )}
      </div>
    </Card>
  );
}

/**
 * The window's mail as one line: dispatches, the messages in them, and what became of the
 * messages. The outcomes are every delivery status, grouped, so they add up to the messages.
 */
function Pipeline({ dashboard }: { dashboard: Dashboard }) {
  const of = dashboard.deliveries;
  const failed = (of.failed ?? 0) + (of.rejected ?? 0);
  const unsent = (of.pending ?? 0) + (of.queued ?? 0) + (of.sending ?? 0);
  const neverSent = (of.shredded ?? 0) + (of.cancelled ?? 0);

  const outcomes = [
    {
      label: "Delivered",
      value: of.delivered ?? 0,
      swatch: "bg-success",
      hint: undefined,
      tone: undefined,
    },
    {
      label: "Failed or rejected",
      value: failed,
      swatch: "bg-danger",
      hint: "They bounced, or the courier refused them. Open a dispatch to send its failed messages again.",
      tone: "danger" as const,
    },
    {
      label: "Not sent yet",
      value: unsent,
      swatch: "bg-muted-foreground/50",
      hint: undefined,
      tone: undefined,
    },
    // Left out when there are none. Where the courier is the shredder this is all of the mail,
    // and without it the parts would not add up to the messages.
    ...(neverSent > 0
      ? [
          {
            label: "Shredded or cancelled",
            value: neverSent,
            swatch: "bg-muted-foreground/25",
            hint: "Accepted by the courier that does not send, or stopped before it was sent. No mail left Clip.",
            tone: undefined,
          },
        ]
      : []),
  ];

  // The second arrow shows only where the outcomes fit on the same line as the two counts;
  // once they wrap under, an arrow at the end of the line would point at nothing.
  // On a wrapper, because the icon font sets its own display and would undo "hidden".
  const arrow = (wide: boolean) => (
    <span aria-hidden="true" className={cn("mt-10 hidden", wide ? "xl:block" : "sm:block")}>
      <i className="fa-sharp fa-regular fa-arrow-right text-muted-foreground/50 text-sm-minus" />
    </span>
  );

  return (
    <div className="p-4">
      <div className="flex flex-wrap items-start gap-x-2 gap-y-1">
        <StatCell
          label="Dispatches"
          value={dashboard.dispatches}
          to="/dispatches"
          size="lg"
          className="min-w-36 overflow-hidden rounded-lg"
        />
        {arrow(false)}
        <StatCell label="Messages" value={dashboard.messages} size="lg" className="min-w-36" />
        {arrow(true)}
        {/* Wide enough for three outcomes side by side, or else a line of its own. */}
        <div className="flex min-w-[min(100%,33rem)] flex-1 flex-wrap">
          {outcomes.map((outcome) => (
            <StatCell
              key={outcome.label}
              label={outcome.label}
              value={outcome.value}
              note={share(outcome.value, dashboard.messages)}
              hint={outcome.hint}
              tone={outcome.tone}
              swatch={outcome.swatch}
              size="lg"
              className="min-w-44 flex-1"
            />
          ))}
        </div>
      </div>

      {/* The numbers above carry the meaning, each keyed to its segment by the square. */}
      <div aria-hidden="true" className="mt-2 flex h-2 gap-0.5 overflow-hidden rounded-sm px-4">
        {outcomes
          .filter((outcome) => outcome.value > 0)
          .map((outcome) => (
            <div
              key={outcome.label}
              className={cn("h-full rounded-xs", outcome.swatch)}
              style={{ flexGrow: outcome.value, flexBasis: 0, minWidth: 2 }}
            />
          ))}
      </div>
    </div>
  );
}

function ClientsTable({ dashboard }: { dashboard: Dashboard }) {
  return (
    <div className="border-border border-t">
      <h3 className="text-foreground-strong px-4 pt-4 pb-2 font-semibold">By client</h3>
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
              <div className="text-right tabular-nums">{count(client.dispatches)}</div>
              <div className="text-right tabular-nums">{count(client.messages)}</div>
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
    </div>
  );
}

/** One block in place of a row of zeros and an empty table. */
function EmptyWindow({ span }: { span: string }) {
  return (
    <div className="px-4 py-12 text-center">
      <i
        className="fa-sharp fa-regular fa-inbox text-muted-foreground/50 text-2xl"
        aria-hidden="true"
      />
      <p className="text-foreground-strong mt-3 font-semibold">
        No mail was submitted in the last {span}
      </p>
      <p className="text-muted-foreground mt-1 text-sm">
        Pick a longer period to see earlier mail.
      </p>
    </div>
  );
}

/**
 * The home page. It leads with whether mail is moving and what is true right now, whatever the
 * window. Under that is the mail submitted in the window and what became of it, with the window
 * switch beside the figures it changes.
 */
export function DashboardPage() {
  const [days, setDays] = useState<number>(1);
  const isOperator = useSession().data?.isOperator ?? false;

  const dashboard = useQuery({
    queryKey: ["dashboard", days],
    queryFn: () => api<Dashboard>(withQuery("/operator/dashboard", { days })),
    // The last window's numbers stay up while the next one loads, so the page does not blank.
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
  const failed = d ? (d.deliveries.failed ?? 0) + (d.deliveries.rejected ?? 0) : 0;

  return (
    <PageContainer width="wide">
      <PageHeader
        title="Dashboard"
        subtitle={
          clients.data ? (
            <>
              Mail handed to Clip by{" "}
              <Link to="/clients" className="text-link hover:underline">
                {plural(clients.data.length, "client", "clients")}
              </Link>
              , and what became of it
            </>
          ) : (
            "Mail handed to Clip, and what became of it"
          )
        }
        restricted={[
          "An operator sees every client's mail.",
          "A manager sees only the mail of the clients they manage, and every number on this page counts those alone.",
          "Clip delivers what its clients hand over. A client's own records, such as a dispatch waiting for approval, stay with that client.",
        ]}
      />

      {dashboard.isError && (
        <PageError error={dashboard.error} onRetry={() => void dashboard.refetch()} />
      )}

      {d ? (
        <FlowCard dashboard={d} failed={failed} span={span} couriers={couriers.data} />
      ) : (
        dashboard.isPending && <PageLoading rows={3} />
      )}

      <section aria-labelledby="window-heading" className="space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id="window-heading" className="lm-eyebrow">
            Submitted in the last {span}
          </h2>
          <WindowSelector value={days} onChange={setDays} />
        </div>

        {d && (
          <Card className="overflow-hidden">
            {d.messages === 0 ? (
              <EmptyWindow span={span} />
            ) : (
              <>
                <Pipeline dashboard={d} />
                <ClientsTable dashboard={d} />
              </>
            )}
          </Card>
        )}
      </section>
    </PageContainer>
  );
}
