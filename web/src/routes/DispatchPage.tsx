import { useCallback, useState } from "react";
import { Link, useParams } from "react-router";
import { useInfiniteQuery, useQuery, useQueryClient } from "@tanstack/react-query";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { CopyableId } from "@/components/ui/copyable-id";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import { DeliverySheet } from "@/components/DeliverySheet";
import { DispatchActions } from "@/components/DispatchActions";
import { FilterSelect, SearchInput } from "@/components/Filters";
import { EmptyState, Fact, PageError, PageLoading } from "@/components/PageState";
import { StateBadge, StatusBadge, StatusCounts } from "@/components/StatusBadge";
import { api, withQuery } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import { canSend, count, statusText } from "@/lib/status";
import { deliveryStatuses, type Delivery, type DeliveryPage, type Dispatch } from "@/lib/types";

function when(value: string | null, otherwise = "Not yet") {
  return <span className="font-mono text-xs">{value ? formatAbsolute(value) : otherwise}</span>;
}

function Deliveries({ dispatch }: { dispatch: Dispatch }) {
  const [status, setStatus] = useState("");
  const [address, setAddress] = useState("");
  const [open, setOpen] = useState<Delivery | null>(null);
  const onAddress = useCallback((value: string) => setAddress(value), []);
  const queryClient = useQueryClient();

  // A change to one recipient moves the dispatch's counts, and can reopen or complete it.
  function changed(delivery: Delivery) {
    setOpen(delivery);
    void queryClient.invalidateQueries({ queryKey: ["deliveries", dispatch.dispatchId] });
    void queryClient.invalidateQueries({ queryKey: ["dispatch", dispatch.dispatchId] });
    void queryClient.invalidateQueries({ queryKey: ["dispatches"] });
  }

  const deliveries = useInfiniteQuery({
    queryKey: ["deliveries", dispatch.dispatchId, status, address],
    queryFn: ({ pageParam }) =>
      api<DeliveryPage>(
        withQuery(`/operator/dispatches/${dispatch.dispatchId}/deliveries`, {
          status,
          address,
          after: pageParam,
          take: 100,
        }),
      ),
    initialPageParam: null as number | null,
    getNextPageParam: (last) => last.next ?? undefined,
  });

  const rows = deliveries.data?.pages.flatMap((page) => page.items) ?? [];

  return (
    <Card>
      <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-2">
        <CardTitle>Deliveries</CardTitle>
        <div className="flex flex-wrap items-center gap-2">
          <SearchInput
            label="Search recipients"
            placeholder="Recipient address"
            value={address}
            onChange={onAddress}
          />
          <FilterSelect
            label="Status"
            all="Any status"
            value={status}
            onChange={setStatus}
            options={deliveryStatuses.map((value) => ({
              value,
              label: statusText[value].label,
            }))}
          />
        </div>
      </CardHeader>
      <CardContent className="p-0">
        {deliveries.isPending ? (
          <div className="p-4">
            <PageLoading />
          </div>
        ) : deliveries.isError ? (
          <div className="p-4">
            <PageError error={deliveries.error} />
          </div>
        ) : rows.length === 0 ? (
          <EmptyState icon="fa-sharp fa-regular fa-envelope">
            {status || address ? "No delivery matches these filters" : "No recipients yet"}
          </EmptyState>
        ) : (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Recipient</TableHead>
                <TableHead>Status</TableHead>
                <TableHead className="text-right">Attempts</TableHead>
                <TableHead>Last change</TableHead>
                <TableHead>Error</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {rows.map((delivery) => (
                <TableRow key={delivery.deliveryId}>
                  <TableCell>
                    <button
                      type="button"
                      className="text-link text-left font-medium hover:underline"
                      onClick={() => setOpen(delivery)}
                    >
                      {delivery.address}
                    </button>
                    {delivery.name && (
                      <div className="text-muted-foreground text-xs">{delivery.name}</div>
                    )}
                  </TableCell>
                  <TableCell>
                    <StatusBadge status={delivery.status} />
                  </TableCell>
                  <TableCell className="text-right font-mono">{delivery.attempts}</TableCell>
                  <TableCell className="font-mono text-xs whitespace-nowrap">
                    {formatAbsolute(delivery.settledAt ?? delivery.sentAt ?? delivery.updatedAt)}
                  </TableCell>
                  <TableCell className="text-danger max-w-sm truncate text-sm">
                    {delivery.error}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </CardContent>

      {deliveries.hasNextPage && (
        <div className="border-border border-t p-3">
          <Button
            variant="outline"
            onClick={() => deliveries.fetchNextPage()}
            disabled={deliveries.isFetchingNextPage}
          >
            {deliveries.isFetchingNextPage ? "Loading" : "Show more recipients"}
          </Button>
        </div>
      )}

      <DeliverySheet
        delivery={open}
        canSend={canSend(dispatch)}
        onChanged={changed}
        onClose={() => setOpen(null)}
      />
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
      <PageContainer width="wide">
        <PageLoading />
      </PageContainer>
    );

  if (dispatch.isError)
    return (
      <PageContainer width="wide">
        <PageError error={dispatch.error} />
        <Link to="/" className="text-link text-sm hover:underline">
          Back to the dispatches.
        </Link>
      </PageContainer>
    );

  const d = dispatch.data;

  return (
    <PageContainer width="wide">
      <Link to="/" className="text-muted-foreground hover:text-foreground text-sm">
        <i className="fa-sharp fa-regular fa-arrow-left mr-1" aria-hidden="true" />
        Dispatches
      </Link>

      <PageHeader
        title={d.label ?? d.subject ?? d.dispatchId}
        subtitle={`${d.clientName}, ${count(d.deliveryCount)} ${d.deliveryCount === 1 ? "recipient" : "recipients"}`}
        actions={
          <>
            <StateBadge state={d.state} />
            <DispatchActions dispatch={d} onNotice={setNotice} />
          </>
        }
      />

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

      <Card>
        <CardContent className="space-y-4 pt-6">
          <dl className="grid grid-cols-2 gap-4 md:grid-cols-4">
            <Fact label="From">
              {d.fromName ? `${d.fromName} <${d.fromAddress}>` : d.fromAddress}
            </Fact>
            <Fact label="Sending domain">
              <span className="font-mono text-xs">{d.domain}</span>
            </Fact>
            <Fact label="Reply to">{d.replyTo ?? "None"}</Fact>
            <Fact label="Tag">{d.tag ?? "None"}</Fact>
            <Fact label="Submitted">{when(d.createdAt)}</Fact>
            <Fact label="Send time">{when(d.sendAt, "As soon as possible")}</Fact>
            <Fact label="Sealed">{when(d.sealedAt)}</Fact>
            <Fact label="Completed">{when(d.completedAt)}</Fact>
            {d.heldAt && d.state === "held" && (
              <Fact label="Held">
                {when(d.heldAt)} {d.heldBy && <span className="text-xs">by {d.heldBy}</span>}
              </Fact>
            )}
            {d.cancelledAt && (
              <Fact label="Cancelled">
                {when(d.cancelledAt)}{" "}
                {d.cancelledBy && <span className="text-xs">by {d.cancelledBy}</span>}
              </Fact>
            )}
            {d.sweptAt && <Fact label="Bodies removed">{when(d.sweptAt)}</Fact>}
            <div className="col-span-2 md:col-span-4">
              <Fact label="Subject">{d.subject ?? "Each recipient has their own"}</Fact>
            </div>
            <div className="col-span-2 md:col-span-4">
              <Fact label="Deliveries">
                <StatusCounts counts={d.deliveries} />
              </Fact>
            </div>
          </dl>
          <div className="flex flex-col gap-1">
            <CopyableId label="Dispatch" value={d.dispatchId} />
          </div>
        </CardContent>
      </Card>

      <Deliveries dispatch={d} />
    </PageContainer>
  );
}
