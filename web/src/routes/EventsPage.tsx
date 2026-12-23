import { useCallback, useEffect } from "react";
import { Link, useSearchParams } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { PageHeader } from "@/components/ui/page-header";
import { PageError, PageLoading } from "@/components/PageState";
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
import { PAGE_SIZE } from "@/lib/controls";
import { formatAbsolute, formatDate } from "@/lib/dates";
import { eventTypeText } from "@/lib/status";
import {
  courierEventTypes,
  type Client,
  type EventQueuePart,
  type ReportedEventPage,
} from "@/lib/types";

const COLUMNS: GridColumn[] = [
  { key: "actions", width: "72px" },
  { key: "occurredAt", label: "Time", width: "190px" },
  { key: "type", label: "Event", width: "190px" },
  { key: "recipient", label: "Recipient" },
  { key: "domain", label: "Sending domain", width: "210px" },
  { key: "queue", label: "Queue", width: "170px" },
  { key: "mail", label: "Dispatch" },
  { key: "reason", label: "Reason" },
];

const MATCHED_LABEL: Record<string, string> = {
  true: "Sent through this Clip",
  false: "Not sent through this Clip",
};

export function EventsPage() {
  const [params, setParams] = useSearchParams();
  const type = params.get("type") ?? "";
  const client = params.get("app") ?? params.get("client") ?? "";
  const matched = params.get("matched") ?? "";
  // The two parts of a queue's name, whatever this deployment calls them.
  const queue1 = params.get("queue1") ?? "";
  const queue2 = params.get("queue2") ?? "";
  const search = params.get("search") ?? "";
  const page = Math.max(1, Number.parseInt(params.get("page") ?? "", 10) || 1);

  // The filters live in the address, so a filtered list can be bookmarked and sent to someone.
  // Any change to what is asked for goes back to the first page.
  const update = useCallback(
    (changes: Record<string, string>) =>
      setParams(
        (current) => {
          const next = new URLSearchParams(current);
          for (const [name, value] of Object.entries(changes)) {
            if (value) next.set(name, value);
            else next.delete(name);
          }
          if (!("page" in changes)) next.delete("page");
          // What this filter was called in addresses saved before 2026-12-23.
          if ("app" in changes) next.delete("client");
          return next;
        },
        { replace: true },
      ),
    [setParams],
  );

  const settled = useDebouncedValue(search.trim(), 300);
  const filtering = Boolean(type || client || matched || queue1 || queue2 || settled);

  const clients = useQuery({
    queryKey: ["clients"],
    queryFn: () => api<Client[]>("/operator/clients"),
  });

  // The parts of the senders' queue names, such as an environment, each a filter of its own.
  // What they are called is the deployment's to say, so a deployment that says nothing has none.
  const queues = useQuery({
    queryKey: ["reported-events", "queues"],
    queryFn: () => api<EventQueuePart[]>("/operator/events/queues"),
    staleTime: 5 * 60 * 1000,
  });
  const queueParts = [
    { param: "queue1", value: queue1, part: queues.data?.[0] },
    { param: "queue2", value: queue2, part: queues.data?.[1] },
  ].filter((x) => x.part && (x.part.values.length > 0 || x.value));

  const events = useQuery({
    queryKey: ["reported-events", type, client, matched, queue1, queue2, settled, page],
    queryFn: () =>
      api<ReportedEventPage>(
        withQuery("/operator/events", {
          type,
          client,
          matched,
          queue1,
          queue2,
          search: settled,
          page,
          pageSize: PAGE_SIZE,
        }),
      ),
    placeholderData: keepPreviousData,
  });

  const baseline = useQuery({
    queryKey: ["reported-events", "baseline-total"],
    queryFn: () => api<ReportedEventPage>("/operator/events?pageSize=1"),
    enabled: filtering,
    staleTime: 60 * 1000,
  });

  const total = events.data?.total ?? 0;
  // How far back the list goes: the oldest event that matches, which the API reports.
  const oldestAt = events.data?.oldestAt;
  const since = oldestAt ? ` since ${formatDate(oldestAt)}` : "";
  const totalPages = Math.max(1, Math.ceil(total / PAGE_SIZE));
  const start = total === 0 ? 0 : (page - 1) * PAGE_SIZE + 1;
  const end = Math.min(page * PAGE_SIZE, total);

  const toPage = useCallback(
    (next: number) => update({ page: next === 1 ? "" : String(next) }),
    [update],
  );

  useEffect(() => {
    if (events.data && !events.isPlaceholderData && page > totalPages) toPage(totalPages);
  }, [events.data, events.isPlaceholderData, page, totalPages, toPage]);

  const clientName = clients.data?.find((c) => c.handle === client)?.name ?? client;

  const chips = [
    type && { key: "type", label: type, clear: () => update({ type: "" }) },
    client && { key: "client", label: clientName, clear: () => update({ app: "" }) },
    matched && {
      key: "matched",
      label: MATCHED_LABEL[matched] ?? matched,
      clear: () => update({ matched: "" }),
    },
    ...queueParts
      .filter((x) => x.value)
      .map((x) => ({
        key: x.param,
        label: `${x.part!.label}: ${x.value}`,
        clear: () => update({ [x.param]: "" }),
      })),
  ].filter(Boolean) as FilterChip[];

  const clearAll = () =>
    update({ type: "", app: "", matched: "", queue1: "", queue2: "", search: "" });

  return (
    <SearchContainer>
      <PageHeader
        title="Events"
        subtitle={
          <span className="block min-h-[18px]">
            {events.data &&
              (filtering
                ? baseline.data
                  ? `${total.toLocaleString()} of ${baseline.data.total.toLocaleString()} match these filters`
                  : `${total.toLocaleString()} match these filters`
                : `${total.toLocaleString()} ${total === 1 ? "event" : "events"} reported by the couriers${since}, newest first`)}
          </span>
        }
        restricted={[
          "An operator sees every event, including those about mail Clip did not send.",
          "An event's payload is removed with its mail's bodies, and an event that matched no delivery is removed at the same age.",
        ]}
      />

      <SearchCard>
        <SearchToolbar>
          <SearchInput
            value={search}
            onChange={(value) => update({ search: value })}
            placeholder="Search by recipient, domain, queue, courier message id or reason"
          />

          <SelectControl
            label="Event"
            value={type}
            onChange={(value) => update({ type: value })}
            className="min-w-[170px]"
          >
            <option value="">Event: any</option>
            {courierEventTypes.map((value) => (
              <option key={value} value={value}>
                {value}
              </option>
            ))}
          </SelectControl>

          <SelectControl
            label="App"
            value={client}
            onChange={(value) => update({ app: value })}
            className="max-w-[240px] min-w-[170px]"
          >
            <option value="">App: all</option>
            {(clients.data ?? []).map((c) => (
              <option key={c.handle} value={c.handle}>
                {c.name}
              </option>
            ))}
          </SelectControl>

          <SelectControl
            label="Mail"
            value={matched}
            onChange={(value) => update({ matched: value })}
            className="min-w-[190px]"
          >
            <option value="">Mail: any</option>
            <option value="true">{MATCHED_LABEL.true}</option>
            <option value="false">{MATCHED_LABEL.false}</option>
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
        </SearchToolbar>

        <FilterChips chips={chips} onClearAll={clearAll} />

        {events.isPending ? (
          <div className="p-4">
            <PageLoading />
          </div>
        ) : events.isError ? (
          <div className="p-4">
            <PageError error={events.error} onRetry={() => void events.refetch()} />
          </div>
        ) : total === 0 ? (
          <SearchEmpty
            message={
              filtering ? "No event matches these filters" : "No courier has reported anything yet"
            }
            onClearAll={filtering ? clearAll : undefined}
          />
        ) : (
          <GridScroller minWidth={1466}>
            <GridHeader columns={COLUMNS} />
            <GridBody>
              {events.data.items.map((event) => (
                <GridRow key={event.eventId}>
                  {/* A worded link opens the event. A time or an address that looked like a link
                      would be taken for something else, and an icon has to be learned. */}
                  <Link
                    to={`/events/${event.eventId}`}
                    aria-label={`View the event of ${formatAbsolute(event.occurredAt)}`}
                    className="text-link font-medium hover:underline"
                  >
                    View
                  </Link>
                  <span className="font-mono text-xs whitespace-nowrap">
                    {formatAbsolute(event.occurredAt)}
                  </span>
                  <Badge variant="outline">{eventTypeText(event)}</Badge>
                  <div className="truncate" title={event.recipient ?? undefined}>
                    {event.recipient ?? <span className="text-muted-foreground">No recipient</span>}
                  </div>
                  <div className="truncate font-mono text-xs" title={event.domain ?? undefined}>
                    {event.domain}
                  </div>
                  {/* The sender's own word for where the message came from. Mail with none is
                      told apart by what it was sent with, which is all the courier knows. */}
                  <div className="min-w-0">
                    {event.queue ? (
                      <div className="truncate font-mono text-xs" title={event.queue}>
                        {event.queue}
                      </div>
                    ) : event.credential ? (
                      <>
                        <div className="text-muted-foreground text-xs">Sent with</div>
                        <div
                          className="text-muted-foreground truncate font-mono text-xs"
                          title={event.credential}
                        >
                          {event.credential}
                        </div>
                      </>
                    ) : null}
                  </div>
                  <div className="min-w-0">
                    {event.dispatchId ? (
                      <>
                        <Link
                          to={`/dispatches/${event.dispatchId}`}
                          className="text-link block truncate hover:underline"
                        >
                          {event.dispatchLabel ?? event.dispatchId}
                        </Link>
                        <div className="text-muted-foreground truncate text-xs">
                          {event.clientName}
                        </div>
                      </>
                    ) : (
                      <span className="text-muted-foreground whitespace-nowrap">
                        Not sent through this Clip
                      </span>
                    )}
                  </div>
                  <div className="truncate" title={event.reason ?? undefined}>
                    {event.code && <span className="font-mono">{event.code} </span>}
                    {event.reason}
                  </div>
                </GridRow>
              ))}
            </GridBody>
          </GridScroller>
        )}

        {total > 0 && (
          <Pager
            page={page}
            totalPages={totalPages}
            start={start}
            end={end}
            isFetching={events.isFetching}
            onPage={toPage}
          />
        )}
      </SearchCard>
    </SearchContainer>
  );
}
