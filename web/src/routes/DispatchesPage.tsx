import { useCallback } from "react";
import { Link, useSearchParams } from "react-router";
import { useInfiniteQuery, useQuery } from "@tanstack/react-query";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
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
import { FilterSelect, SearchInput } from "@/components/Filters";
import { EmptyState, PageError, PageLoading } from "@/components/PageState";
import { useSession } from "@/hooks/useSession";
import { StateBadge, StatusCounts } from "@/components/StatusBadge";
import { api, withQuery } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import { count, stateText } from "@/lib/status";
import { dispatchStates, type Client, type DispatchPage } from "@/lib/types";

export function DispatchesPage() {
  const [params, setParams] = useSearchParams();
  const state = params.get("state") ?? "";
  const client = params.get("client") ?? "";
  const search = params.get("search") ?? "";

  // The filters live in the address, so a filtered list can be bookmarked and sent to someone.
  const set = useCallback(
    (name: string, value: string) =>
      setParams(
        (current) => {
          const next = new URLSearchParams(current);
          if (value) next.set(name, value);
          else next.delete(name);
          return next;
        },
        { replace: true },
      ),
    [setParams],
  );

  const setSearch = useCallback((value: string) => set("search", value), [set]);

  const clients = useQuery({
    queryKey: ["clients"],
    queryFn: () => api<Client[]>("/operator/clients"),
  });

  // A manager is listed only their own clients, so with one there is nothing to choose.
  const isOperator = useSession().data?.isOperator ?? false;
  const choosesClient = isOperator || (clients.data?.length ?? 0) > 1;

  const dispatches = useInfiniteQuery({
    queryKey: ["dispatches", state, client, search],
    queryFn: ({ pageParam }) =>
      api<DispatchPage>(
        withQuery("/operator/dispatches", { state, client, search, before: pageParam, take: 50 }),
      ),
    initialPageParam: "",
    getNextPageParam: (last) => last.next ?? undefined,
  });

  const rows = dispatches.data?.pages.flatMap((page) => page.items) ?? [];
  const filtered = Boolean(state || client || search);

  return (
    <PageContainer width="wide">
      <PageHeader
        title="Dispatches"
        subtitle={
          isOperator
            ? "Every message Clip was handed, from every client, newest first"
            : "Every message Clip was handed by the clients you manage, newest first"
        }
      />

      <div className="flex flex-wrap items-center gap-2">
        <SearchInput
          label="Search dispatches"
          placeholder="Label, subject or dispatch id"
          value={search}
          onChange={setSearch}
        />
        <FilterSelect
          label="State"
          all="Any state"
          value={state}
          onChange={(value) => set("state", value)}
          options={dispatchStates.map((value) => ({ value, label: stateText[value].label }))}
        />
        {choosesClient && (
          <FilterSelect
            label="Client"
            all="Any client"
            value={client}
            onChange={(value) => set("client", value)}
            options={(clients.data ?? []).map((c) => ({ value: c.handle, label: c.name }))}
          />
        )}
      </div>

      <Card>
        <CardContent className="p-0">
          {dispatches.isPending ? (
            <div className="p-4">
              <PageLoading />
            </div>
          ) : dispatches.isError ? (
            <div className="p-4">
              <PageError error={dispatches.error} />
            </div>
          ) : rows.length === 0 ? (
            <EmptyState icon="fa-sharp fa-regular fa-paper-plane">
              {filtered
                ? "No dispatch matches these filters"
                : "No dispatch has been submitted yet"}
            </EmptyState>
          ) : (
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Dispatch</TableHead>
                  <TableHead>Client</TableHead>
                  <TableHead>State</TableHead>
                  <TableHead>Send time</TableHead>
                  <TableHead className="text-right">Recipients</TableHead>
                  <TableHead>Deliveries</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {rows.map((dispatch) => (
                  <TableRow key={dispatch.dispatchId}>
                    <TableCell className="max-w-xs">
                      <Link
                        to={`/dispatches/${dispatch.dispatchId}`}
                        className="text-link font-medium hover:underline"
                      >
                        {dispatch.label ?? dispatch.subject ?? dispatch.dispatchId}
                      </Link>
                      <div className="text-muted-foreground truncate font-mono text-xs">
                        {dispatch.dispatchId}
                      </div>
                    </TableCell>
                    <TableCell>{dispatch.clientName}</TableCell>
                    <TableCell>
                      <StateBadge state={dispatch.state} />
                    </TableCell>
                    <TableCell className="font-mono text-xs whitespace-nowrap">
                      {formatAbsolute(dispatch.sendAt ?? dispatch.createdAt)}
                    </TableCell>
                    <TableCell className="text-right font-mono">
                      {count(dispatch.deliveryCount)}
                    </TableCell>
                    <TableCell>
                      <StatusCounts counts={dispatch.deliveries} />
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          )}
        </CardContent>
      </Card>

      {dispatches.hasNextPage && (
        <Button
          variant="outline"
          onClick={() => dispatches.fetchNextPage()}
          disabled={dispatches.isFetchingNextPage}
        >
          {dispatches.isFetchingNextPage ? "Loading" : "Show older dispatches"}
        </Button>
      )}
    </PageContainer>
  );
}
