import { useCallback, useEffect, useState } from "react";
import { useParams } from "react-router";
import { keepPreviousData, useQuery, useQueryClient } from "@tanstack/react-query";
import { Card } from "@/components/ui/card";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import { BackLink } from "@/components/BackLink";
import { DeliverySheet } from "@/components/DeliverySheet";
import { DispatchActions } from "@/components/DispatchActions";
import { GroupCard, type GroupField } from "@/components/GroupCard";
import {
  PageError,
  PageFailed,
  PageLoading,
  PageSkeleton,
  RecordNotFound,
} from "@/components/PageState";
import {
  FilterChips,
  GridBody,
  GridHeader,
  GridRow,
  GridScroller,
  Pager,
  SearchCard,
  SearchEmpty,
  SearchInput,
  SearchToolbar,
  SelectControl,
  type FilterChip,
  type GridColumn,
} from "@/components/SearchPage";
import { ReasonLine } from "@/components/ReasonLine";
import { StateBadge, StatusBadge } from "@/components/StatusBadge";
import { SystemIdentifiers } from "@/components/SystemIdentifiers";
import { useDebouncedValue } from "@/hooks/useDebouncedValue";
import { api, isNotFound, withQuery } from "@/lib/api";
import { PAGE_SIZE } from "@/lib/controls";
import { formatAbsolute, formatDate, formatRelative } from "@/lib/dates";
import { canSend, count, plural, statusText } from "@/lib/status";
import {
  deliveryStatuses,
  type Delivery,
  type DeliveryPage,
  type DeliveryStatus,
  type Dispatch,
} from "@/lib/types";

const COLUMNS: GridColumn[] = [
  { key: "recipient", label: "Recipient" },
  { key: "status", label: "Status", width: "120px" },
  { key: "attempts", label: "Attempts", align: "end", width: "100px" },
  { key: "changed", label: "Last change", width: "185px" },
  { key: "reason", label: "Reason", width: "36%" },
];

/**
 * Why a delivery is where it is: what went wrong when something did, and otherwise why Clip sent
 * or shredded it. A reason wraps and is never cut short, since reading it is the point.
 */
function Why({ delivery }: { delivery: Delivery }) {
  if (delivery.error)
    return (
      <div className="text-danger truncate" title={delivery.error}>
        {delivery.error}
      </div>
    );

  const copies = delivery.removedCopies.length;

  return (
    <div>
      {delivery.reason && (
        <ReasonLine reason={{ code: delivery.reason, detail: delivery.reasonDetail }} />
      )}
      {copies > 0 && (
        <div className="text-muted-foreground text-xs" title={delivery.removedCopies.join(", ")}>
          {plural(copies, "copy", "copies")} not sent
        </div>
      )}
    </div>
  );
}

/** A value that is not there, said quietly so it does not read as data. */
function Absent({ children }: { children: React.ReactNode }) {
  return <span className="text-muted-foreground font-normal">{children}</span>;
}

/**
 * A moment on the timeline: the time itself, how long ago underneath, and who did it when someone
 * did. A moment still to come reads "Not yet" rather than leaving a gap.
 */
function moment(
  label: string,
  at: string | null,
  options: { by?: string | null; otherwise?: string } = {},
): GroupField {
  if (!at) return { label, value: <Absent>{options.otherwise ?? "Not yet"}</Absent> };

  const ago = formatRelative(at);
  return {
    label,
    value: formatAbsolute(at),
    sub: options.by ? `${ago} by ${options.by}` : ago,
  };
}

function Deliveries({ dispatch }: { dispatch: Dispatch }) {
  const [status, setStatus] = useState("");
  const [address, setAddress] = useState("");
  const [page, setPage] = useState(1);
  const [open, setOpen] = useState<Delivery | null>(null);
  const queryClient = useQueryClient();

  const settled = useDebouncedValue(address.trim(), 300);
  const filtering = Boolean(status || settled);

  // A change to one recipient moves the dispatch's counts, and can reopen or complete it.
  function changed(delivery: Delivery) {
    setOpen(delivery);
    void queryClient.invalidateQueries({ queryKey: ["deliveries", dispatch.dispatchId] });
    void queryClient.invalidateQueries({ queryKey: ["dispatch", dispatch.dispatchId] });
    void queryClient.invalidateQueries({ queryKey: ["dispatches"] });
  }

  const deliveries = useQuery({
    queryKey: ["deliveries", dispatch.dispatchId, status, settled, page],
    queryFn: () =>
      api<DeliveryPage>(
        withQuery(`/operator/dispatches/${dispatch.dispatchId}/deliveries`, {
          status,
          address: settled,
          page,
          pageSize: PAGE_SIZE,
        }),
      ),
    placeholderData: keepPreviousData,
  });

  const total = deliveries.data?.total ?? 0;
  const totalPages = Math.max(1, Math.ceil(total / PAGE_SIZE));
  const start = total === 0 ? 0 : (page - 1) * PAGE_SIZE + 1;
  const end = Math.min(page * PAGE_SIZE, total);

  // Any change to what is asked for goes back to the first page, as on the lists.
  const filter = useCallback((change: () => void) => {
    change();
    setPage(1);
  }, []);

  // Sending one recipient again can move the last of a status out of a filtered page, so a page
  // that no longer exists falls back to the last one that does.
  useEffect(() => {
    if (deliveries.data && !deliveries.isPlaceholderData && page > totalPages) setPage(totalPages);
  }, [deliveries.data, deliveries.isPlaceholderData, page, totalPages]);

  const chips = [
    status && {
      key: "status",
      label: statusText[status as DeliveryStatus]?.label ?? status,
      clear: () => filter(() => setStatus("")),
    },
  ].filter(Boolean) as FilterChip[];

  const clearAll = () =>
    filter(() => {
      setStatus("");
      setAddress("");
    });

  return (
    <section className="space-y-2">
      <h2 className="text-sm font-semibold">Deliveries</h2>

      <SearchCard>
        <SearchToolbar>
          <SearchInput
            value={address}
            onChange={(value) => filter(() => setAddress(value))}
            placeholder="Search by recipient address"
          />
          <SelectControl
            label="Status"
            value={status}
            onChange={(value) => filter(() => setStatus(value))}
            className="min-w-[170px]"
          >
            <option value="">Status: any</option>
            {deliveryStatuses.map((value) => (
              <option key={value} value={value}>
                {statusText[value].label}
              </option>
            ))}
          </SelectControl>
        </SearchToolbar>

        <FilterChips chips={chips} onClearAll={clearAll} />

        {deliveries.isPending ? (
          <div className="p-4">
            <PageLoading />
          </div>
        ) : deliveries.isError ? (
          <div className="p-4">
            <PageError error={deliveries.error} onRetry={() => void deliveries.refetch()} />
          </div>
        ) : total === 0 ? (
          <SearchEmpty
            message={filtering ? "No delivery matches these filters" : "No recipients yet"}
            onClearAll={filtering ? clearAll : undefined}
          />
        ) : (
          <GridScroller minWidth={940}>
            <GridHeader columns={COLUMNS} />
            <GridBody>
              {deliveries.data.items.map((delivery) => (
                <GridRow key={delivery.deliveryId}>
                  <div className="min-w-0">
                    <button
                      type="button"
                      className="text-link block max-w-full truncate text-left font-medium hover:underline"
                      onClick={() => setOpen(delivery)}
                    >
                      {delivery.address}
                    </button>
                    {delivery.name && (
                      <div className="text-muted-foreground truncate text-xs">{delivery.name}</div>
                    )}
                  </div>
                  <StatusBadge status={delivery.status} />
                  <div className="text-right font-mono">{delivery.attempts}</div>
                  <span className="font-mono text-xs whitespace-nowrap">
                    {formatAbsolute(delivery.settledAt ?? delivery.sentAt ?? delivery.updatedAt)}
                  </span>
                  <Why delivery={delivery} />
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
            isFetching={deliveries.isFetching}
            onPage={setPage}
          />
        )}
      </SearchCard>

      <DeliverySheet
        delivery={open}
        canSend={canSend(dispatch)}
        onChanged={changed}
        onClose={() => setOpen(null)}
      />
    </section>
  );
}

/** How many recipients are in each status, each with what the status means. */
function StatusTally({ dispatch }: { dispatch: Dispatch }) {
  const present = deliveryStatuses.filter((status) => (dispatch.deliveries[status] ?? 0) > 0);

  return (
    <Card className="overflow-hidden">
      <div className="border-border bg-muted/30 border-b px-4 py-2.5">
        <h3 className="lm-eyebrow">Delivery status</h3>
      </div>
      <div className="px-4 py-1">
        {present.length === 0 ? (
          <p className="text-muted-foreground py-6 text-center text-sm">No recipients yet</p>
        ) : (
          present.map((status) => (
            <div
              key={status}
              className="border-border/50 flex items-baseline justify-between gap-4 border-b py-2.5 last:border-0"
            >
              <div className="min-w-0">
                <StatusBadge status={status} />
                <p className="text-muted-foreground mt-1 text-xs">{statusText[status].meaning}</p>
              </div>
              <span className="text-sm font-semibold">
                {count(dispatch.deliveries[status] ?? 0)}
              </span>
            </div>
          ))
        )}
      </div>
    </Card>
  );
}

export function DispatchPage() {
  const { dispatchId = "" } = useParams();
  const [notice, setNotice] = useState<{ text: string; failed?: boolean } | null>(null);

  const dispatch = useQuery({
    queryKey: ["dispatch", dispatchId],
    queryFn: () => api<Dispatch>(`/operator/dispatches/${dispatchId}`),
  });

  if (dispatch.isPending)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        <PageSkeleton />
      </PageContainer>
    );

  if (dispatch.isError)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        {isNotFound(dispatch.error) ? (
          <RecordNotFound
            title="Dispatch not found"
            back={<BackLink to="/dispatches">Dispatches</BackLink>}
          >
            No dispatch has the id <span className="font-mono">{dispatchId}</span>, or it belongs to
            a client you don't manage.
          </RecordNotFound>
        ) : (
          <PageFailed
            title="Couldn't load the dispatch"
            back={<BackLink to="/dispatches">Dispatches</BackLink>}
            error={dispatch.error}
            onRetry={() => void dispatch.refetch()}
          />
        )}
      </PageContainer>
    );

  const d = dispatch.data;

  return (
    <PageContainer width="full" className="max-w-[1100px]">
      <div className="space-y-1.5">
        <BackLink to="/dispatches">Dispatches</BackLink>
        <PageHeader
          title={
            <span className="flex flex-wrap items-center gap-2">
              {d.label ?? d.subject ?? d.dispatchId}
              <StateBadge state={d.state} />
            </span>
          }
          subtitle={`${d.clientName} · ${plural(d.deliveryCount, "recipient", "recipients")} · submitted ${formatDate(d.createdAt)}`}
          actions={<DispatchActions dispatch={d} onNotice={setNotice} />}
        />
      </div>

      {notice && (
        <p
          role={notice.failed ? "alert" : "status"}
          className={
            notice.failed
              ? "border-danger/30 bg-danger/10 text-danger rounded-lg border px-4 py-2 text-sm"
              : "border-border bg-muted rounded-lg border px-4 py-2 text-sm"
          }
        >
          {notice.text}
        </p>
      )}

      <div className="grid items-start gap-4 lg:grid-cols-2">
        <GroupCard
          title="Message"
          fields={[
            {
              label: "Subject",
              value: d.subject ?? <Absent>Each recipient has their own</Absent>,
            },
            {
              label: "From",
              value: d.fromName ? `${d.fromName} <${d.fromAddress}>` : d.fromAddress,
            },
            { label: "Reply to", value: d.replyTo ?? <Absent>not set</Absent> },
            { label: "Sending domain", value: <span className="font-mono">{d.domain}</span> },
            { label: "Tag", value: d.tag ?? <Absent>not set</Absent> },
          ]}
        />

        <GroupCard
          title="Timeline"
          fields={[
            moment("Submitted", d.createdAt),
            moment("Send time", d.sendAt, { otherwise: "As soon as possible" }),
            moment("Sealed", d.sealedAt),
            moment("Completed", d.completedAt),
            ...(d.heldAt && d.state === "held" ? [moment("Held", d.heldAt, { by: d.heldBy })] : []),
            ...(d.cancelledAt ? [moment("Cancelled", d.cancelledAt, { by: d.cancelledBy })] : []),
            ...(d.sweptAt ? [moment("Bodies removed", d.sweptAt)] : []),
          ]}
        />

        <StatusTally dispatch={d} />
      </div>

      <Deliveries dispatch={d} />

      <SystemIdentifiers
        ids={[
          { label: "Dispatch", value: d.dispatchId },
          { label: "Client", value: d.clientHandle },
        ]}
      />
    </PageContainer>
  );
}
