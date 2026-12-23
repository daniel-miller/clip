import { useState } from "react";
import { Link, useSearchParams } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { PageHeader } from "@/components/ui/page-header";
import { PageError, PageLoading } from "@/components/PageState";
import { SegmentedControl } from "@/components/SegmentedControl";
import { ShreddedReason } from "@/components/ShreddedReason";
import { ShreddedSheet } from "@/components/ShreddedSheet";
import {
  FilterChips,
  GridBody,
  GridHeader,
  GridRow,
  GridScroller,
  Pager,
  SearchCard,
  SearchContainer,
  SearchEmpty,
  SearchInput,
  SearchToolbar,
  SelectControl,
  type FilterChip,
  type GridColumn,
} from "@/components/SearchPage";
import { useDebouncedValue } from "@/hooks/useDebouncedValue";
import { api, withQuery } from "@/lib/api";
import { cn } from "@/lib/cn";
import { PAGE_SIZE } from "@/lib/controls";
import { formatAbsolute } from "@/lib/dates";
import { SHREDDED_REASONS, shreddedLabel } from "@/lib/reasons";
import { byDispatch, countDispatches, pick, recipients, type ShreddedPeriod } from "@/lib/shredded";
import { plural } from "@/lib/status";
import type { EventQueuePart, ShreddedList, ShreddedMessage } from "@/lib/types";

/** Below md the app and the reason move under the subject, so their columns go. */
const COLUMNS: GridColumn[] = [
  { key: "subject", label: "Subject" },
  { key: "to", label: "To", width: "22%" },
  { key: "app", label: "App", width: "10%", className: "max-md:hidden" },
  { key: "reason", label: "Reason", width: "185px", className: "max-md:hidden" },
  { key: "shredded", label: "Shredded", width: "195px" },
];

const PERIODS: { value: ShreddedPeriod; label: string }[] = [
  { value: "today", label: "Today" },
  { value: "7d", label: "7 days" },
  { value: "30d", label: "30 days" },
  { value: "all", label: "All" },
];

/** One row for each different reason among the messages, which is nearly always one. */
function reasonsOf(messages: ShreddedMessage[]): ShreddedMessage[] {
  return messages.filter((m, i) => messages.findIndex((x) => x.reason === m.reason) === i);
}

/** A row of the list: one message, or every message of a dispatch under its newest. */
function ShreddedRow({
  messages,
  expanded,
  onToggle,
  nested = false,
  onOpen,
}: {
  messages: ShreddedMessage[];
  expanded?: boolean;
  onToggle?: () => void;
  /** One of the messages under its dispatch's row. */
  nested?: boolean;
  onOpen: (message: ShreddedMessage) => void;
}) {
  const first = messages[0];
  const subject = first.subject ?? first.name;
  const everyone = [...new Set(messages.flatMap(recipients))];
  const reasons = reasonsOf(messages);

  return (
    <GridRow columns={COLUMNS} className={cn(nested && "bg-muted/40")}>
      <div className={cn(nested && "pl-7")}>
        <div className="flex min-w-0 items-center gap-2">
          {onToggle && (
            <button
              type="button"
              aria-expanded={expanded}
              aria-label={`${expanded ? "Hide" : "Show"} the ${messages.length} messages`}
              onClick={onToggle}
              className="text-muted-foreground hover:bg-muted focus-visible:ring-primary -ml-1 flex size-5 shrink-0 items-center justify-center rounded focus-visible:ring-2 focus-visible:outline-none"
            >
              <i
                className={cn(
                  "fa-sharp fa-regular text-xs",
                  expanded ? "fa-chevron-down" : "fa-chevron-right",
                )}
                aria-hidden="true"
              />
            </button>
          )}
          <button
            type="button"
            title={subject}
            className="text-link min-w-0 truncate text-left font-medium hover:underline"
            onClick={() => onOpen(first)}
          >
            {subject}
          </button>
          {onToggle && (
            <span className="bg-muted text-muted-foreground rounded-badge shrink-0 px-1.5 py-px text-xs font-medium tabular-nums">
              {messages.length} messages
            </span>
          )}
        </div>
        {first.tag && !nested && (
          <div className="text-muted-foreground mt-0.5 truncate font-mono text-xs">{first.tag}</div>
        )}
        <div className="text-muted-foreground mt-0.5 truncate text-xs md:hidden">
          {[first.client, ...reasons.map((m) => shreddedLabel(m.reason))]
            .filter(Boolean)
            .join(", ")}
        </div>
      </div>
      <div className="flex min-w-0 items-center gap-1.5" title={everyone.join(", ")}>
        <span className="truncate">{everyone[0]}</span>
        {everyone.length > 1 && (
          <span className="border-border text-muted-foreground rounded-badge shrink-0 border px-1.5 text-xs font-medium tabular-nums">
            +{everyone.length - 1}
          </span>
        )}
      </div>
      <div className="truncate">
        {first.client ? (
          <Link
            to={`/apps/${encodeURIComponent(first.client)}`}
            className="text-link text-sm-minus font-mono hover:underline"
          >
            {first.client}
          </Link>
        ) : (
          <span className="text-muted-foreground">Not known</span>
        )}
      </div>
      <div className="flex flex-wrap gap-1">
        {reasons.map((m) => (
          <ShreddedReason key={m.reason ?? ""} code={m.reason} detail={m.reasonDetail} />
        ))}
      </div>
      <span className="text-sm-minus font-mono whitespace-nowrap">
        {formatAbsolute(first.writtenAt)}
      </span>
    </GridRow>
  );
}

export function ShreddedPage() {
  const [params, setParams] = useSearchParams();
  // Every filter lives in the address, so a filtered list can be bookmarked and sent to someone.
  // The two queue parts are called whatever this deployment calls them, as on the events page.
  const queue1 = params.get("queue1") ?? "";
  const queue2 = params.get("queue2") ?? "";
  const search = params.get("search") ?? "";
  const reason = params.get("reason") ?? "";
  const app = params.get("app") ?? "";
  const period = PERIODS.find((p) => p.value === params.get("period"))?.value ?? "all";
  const settled = useDebouncedValue(search.trim(), 150);
  // Looking for a recipient is about messages, and a closed dispatch would hide the one found.
  const flat = Boolean(search.trim()) || params.get("view") === "messages";

  const [open, setOpen] = useState<ShreddedMessage | null>(null);
  const [expanded, setExpanded] = useState<ReadonlySet<string>>(new Set());
  const [page, setPage] = useState(1);

  // Any change to what is asked for goes back to the first page.
  const update = (changes: Record<string, string>) => {
    setParams(
      (current) => {
        const next = new URLSearchParams(current);
        for (const [name, value] of Object.entries(changes)) {
          if (value) next.set(name, value);
          else next.delete(name);
        }
        return next;
      },
      { replace: true },
    );
    setPage(1);
  };

  // The parts of the senders' queue names, each a filter of its own, as on the events page.
  const queues = useQuery({
    queryKey: ["shredded", "queues"],
    queryFn: () => api<EventQueuePart[]>("/operator/shredded/queues"),
    staleTime: 5 * 60 * 1000,
  });
  const queueParts = [
    { param: "queue1", value: queue1, part: queues.data?.[0] },
    { param: "queue2", value: queue2, part: queues.data?.[1] },
  ].filter((x) => x.part && (x.part.values.length > 0 || x.value));

  // The shredder keeps only its newest 500, as many as one read asks for, so they come in one
  // read, and everything but the queue is picked and paged here.
  const shredded = useQuery({
    queryKey: ["shredded", "list", queue1, queue2],
    queryFn: () =>
      api<ShreddedList>(withQuery("/operator/shredded", { take: 500, queue1, queue2 })),
    placeholderData: keepPreviousData,
  });

  const all = shredded.data?.items ?? [];
  const picking = Boolean(settled || reason || app || period !== "all");
  const filtering = picking || Boolean(queue1 || queue2);
  const items = picking ? pick(all, { search: settled, reason, app, period }, new Date()) : all;
  const rows = flat ? items.map((m) => [m]) : byDispatch(items);
  const apps = [...new Set([...all.flatMap((m) => m.client ?? []), ...(app ? [app] : [])])].sort();

  const total = rows.length;
  const totalPages = Math.max(1, Math.ceil(total / PAGE_SIZE));
  // A refetch can leave fewer than the page being read; the last page there is stands in for it.
  const current = Math.min(page, totalPages);
  const start = total === 0 ? 0 : (current - 1) * PAGE_SIZE + 1;
  const end = Math.min(current * PAGE_SIZE, total);

  const dispatches = countDispatches(items);
  const messages = plural(items.length, "message", "messages");
  const counted = flat
    ? picking
      ? `${items.length.toLocaleString()} of ${plural(all.length, "message", "messages")}`
      : messages
    : [
        ...(dispatches > 0 ? [plural(dispatches, "dispatch", "dispatches")] : []),
        picking ? `${messages} of ${all.length.toLocaleString()}` : messages,
      ].join(", ");

  const chips: FilterChip[] = [
    ...(reason
      ? [
          {
            key: "reason",
            label: `Reason: ${shreddedLabel(reason)}`,
            clear: () => update({ reason: "" }),
          },
        ]
      : []),
    ...(app ? [{ key: "app", label: `App: ${app}`, clear: () => update({ app: "" }) }] : []),
    ...queueParts
      .filter((x) => x.value)
      .map((x) => ({
        key: x.param,
        label: `${x.part!.label}: ${x.value}`,
        clear: () => update({ [x.param]: "" }),
      })),
    ...(period !== "all"
      ? [
          {
            key: "period",
            label: `Period: ${PERIODS.find((p) => p.value === period)!.label}`,
            clear: () => update({ period: "" }),
          },
        ]
      : []),
  ];

  const clearAll = () =>
    update({ queue1: "", queue2: "", search: "", reason: "", app: "", period: "" });

  const toggle = (dispatchId: string) =>
    setExpanded((before) => {
      const next = new Set(before);
      if (!next.delete(dispatchId)) next.add(dispatchId);
      return next;
    });

  return (
    <SearchContainer>
      <PageHeader
        title="Shredded mail"
        subtitle={
          <span className="block min-h-[18px]">
            {shredded.data &&
              (!shredded.data.isWriting
                ? "The shredder has no folder to write to here, so it only logs what it shreds"
                : shredded.data.keep > 0
                  ? `Mail accepted and never sent. The newest ${shredded.data.keep.toLocaleString()} messages are kept.`
                  : "Mail accepted and never sent")}
          </span>
        }
        restricted={["An operator sees every shredded message, courier tests included."]}
      />

      <SearchCard>
        <SearchToolbar>
          <SearchInput
            value={search}
            onChange={(value) => update({ search: value })}
            placeholder="Search subject or recipient"
            label="Search shredded mail"
          />
          <SelectControl
            label="Reason"
            value={reason}
            onChange={(value) => update({ reason: value })}
            className="min-w-[170px]"
          >
            <option value="">Reason: any</option>
            {SHREDDED_REASONS.map((r) => (
              <option key={r.code} value={r.code}>
                {r.label}
              </option>
            ))}
          </SelectControl>
          <SelectControl
            label="App"
            value={app}
            onChange={(value) => update({ app: value })}
            className="min-w-[130px]"
          >
            <option value="">App: any</option>
            {apps.map((handle) => (
              <option key={handle} value={handle}>
                {handle}
              </option>
            ))}
          </SelectControl>
          {queueParts.map(({ param, value, part }) => (
            <SelectControl
              key={param}
              label={part!.label}
              value={value}
              onChange={(next) => update({ [param]: next })}
              className="min-w-[170px]"
            >
              <option value="">{part!.label}: any</option>
              {[...new Set([...part!.values, ...(value ? [value] : [])])].map((option) => (
                <option key={option} value={option}>
                  {option}
                </option>
              ))}
            </SelectControl>
          ))}
          <SegmentedControl
            label="Period"
            segments={PERIODS}
            value={period}
            onChange={(value) => update({ period: value === "all" ? "" : value })}
          />
          <div className="ml-auto">
            <SegmentedControl
              label="Show"
              segments={[
                {
                  value: "dispatches",
                  label: "By dispatch",
                  unavailable: search.trim() ? "A search shows each message it finds" : undefined,
                },
                { value: "messages", label: "Each message" },
              ]}
              value={flat ? "messages" : "dispatches"}
              onChange={(value) => update({ view: value === "messages" ? value : "" })}
            />
          </div>
        </SearchToolbar>

        <FilterChips
          chips={chips}
          onClearAll={clearAll}
          count={shredded.data && counted}
          order="Newest first"
        />

        {shredded.isPending ? (
          <div className="p-4">
            <PageLoading />
          </div>
        ) : shredded.isError ? (
          <div className="p-4">
            <PageError error={shredded.error} onRetry={() => void shredded.refetch()} />
          </div>
        ) : total === 0 ? (
          <SearchEmpty
            message={
              filtering ? "No shredded message matches these filters" : "Nothing has been shredded"
            }
            onClearAll={filtering ? clearAll : undefined}
          />
        ) : (
          <GridScroller minWidth={1000} className="max-md:min-w-[620px]!">
            <GridHeader columns={COLUMNS} />
            <GridBody>
              {rows.slice(start - 1, end).flatMap((group) => {
                const dispatchId = group[0].dispatchId;
                if (group.length === 1 || !dispatchId)
                  return [<ShreddedRow key={group[0].name} messages={group} onOpen={setOpen} />];

                const isOpen = expanded.has(dispatchId);
                return [
                  <ShreddedRow
                    key={dispatchId}
                    messages={group}
                    expanded={isOpen}
                    onToggle={() => toggle(dispatchId)}
                    onOpen={setOpen}
                  />,
                  ...(isOpen
                    ? group.map((m) => (
                        <ShreddedRow key={m.name} messages={[m]} nested onOpen={setOpen} />
                      ))
                    : []),
                ];
              })}
            </GridBody>
          </GridScroller>
        )}

        {total > 0 && (
          <>
            <Pager
              page={current}
              totalPages={totalPages}
              start={start}
              end={end}
              isFetching={shredded.isFetching}
              onPage={setPage}
            />
            <p className="border-border bg-muted/40 text-muted-foreground text-sm-minus border-t px-4 py-2.5">
              Select a subject to read the message in a side panel.
            </p>
          </>
        )}
      </SearchCard>

      <ShreddedSheet
        message={open}
        siblings={open?.dispatchId ? all.filter((m) => m.dispatchId === open.dispatchId) : []}
        onOpen={setOpen}
        onClose={() => setOpen(null)}
      />
    </SearchContainer>
  );
}
