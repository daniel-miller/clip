import { useCallback, useEffect } from "react";
import { Link, useSearchParams } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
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
import { StateBadge, StatusCounts } from "@/components/StatusBadge";
import { useDebouncedValue } from "@/hooks/useDebouncedValue";
import { useSession } from "@/hooks/useSession";
import { api, withQuery } from "@/lib/api";
import { PAGE_SIZE } from "@/lib/controls";
import { formatAbsolute } from "@/lib/dates";
import { count, stateText } from "@/lib/status";
import { dispatchStates, type Client, type DispatchPage, type DispatchState } from "@/lib/types";

const COLUMNS: GridColumn[] = [
  { key: "dispatch", label: "Dispatch" },
  { key: "client", label: "Client", width: "180px" },
  { key: "state", label: "State", width: "130px" },
  { key: "sendAt", label: "Send time", width: "170px" },
  { key: "recipients", label: "Recipients", align: "end", width: "130px" },
  { key: "deliveries", label: "Deliveries", width: "260px" },
];

export function DispatchesPage() {
  const [params, setParams] = useSearchParams();
  const state = params.get("state") ?? "";
  const client = params.get("client") ?? "";
  const search = params.get("search") ?? "";
  const page = Math.max(1, Number.parseInt(params.get("page") ?? "", 10) || 1);

  // The filters live in the address, so a filtered list can be bookmarked and sent to someone.
  // Any change to what is asked for goes back to the first page: page 7 of the old result has
  // nothing to do with page 7 of the new one.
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
          return next;
        },
        { replace: true },
      ),
    [setParams],
  );

  const settled = useDebouncedValue(search.trim(), 300);
  const filtering = Boolean(state || client || settled);

  const clients = useQuery({
    queryKey: ["clients"],
    queryFn: () => api<Client[]>("/operator/clients"),
  });

  // A manager is listed only their own clients, so with one there is nothing to choose.
  const isOperator = useSession().data?.isOperator ?? false;
  const choosesClient = isOperator || (clients.data?.length ?? 0) > 1;

  const dispatches = useQuery({
    queryKey: ["dispatches", state, client, settled, page],
    queryFn: () =>
      api<DispatchPage>(
        withQuery("/operator/dispatches", {
          state,
          client,
          search: settled,
          page,
          pageSize: PAGE_SIZE,
        }),
      ),
    // The rows being replaced stay up while the next page loads, so the grid does not collapse
    // to a skeleton between pages.
    placeholderData: keepPreviousData,
  });

  // The "of N" in "12 of 1,234 match these filters". The filtered read counts only what matches,
  // so the total behind it takes its own request; one row is asked for, the count is the point.
  const baseline = useQuery({
    queryKey: ["dispatches", "baseline-total"],
    queryFn: () => api<DispatchPage>("/operator/dispatches?pageSize=1"),
    enabled: filtering,
    staleTime: 5 * 60 * 1000,
  });

  const total = dispatches.data?.total ?? 0;
  const totalPages = Math.max(1, Math.ceil(total / PAGE_SIZE));
  const start = total === 0 ? 0 : (page - 1) * PAGE_SIZE + 1;
  const end = Math.min(page * PAGE_SIZE, total);

  const toPage = useCallback(
    (next: number) => update({ page: next === 1 ? "" : String(next) }),
    [update],
  );

  // A link to page 9 of a list that has since shrunk to 3 lands on the last page, not on nothing.
  useEffect(() => {
    if (dispatches.data && !dispatches.isPlaceholderData && page > totalPages) toPage(totalPages);
  }, [dispatches.data, dispatches.isPlaceholderData, page, totalPages, toPage]);

  const clientName = clients.data?.find((c) => c.handle === client)?.name ?? client;

  const chips = [
    state && {
      key: "state",
      label: stateText[state as DispatchState]?.label ?? state,
      clear: () => update({ state: "" }),
    },
    client && { key: "client", label: clientName, clear: () => update({ client: "" }) },
  ].filter(Boolean) as FilterChip[];

  const clearAll = () => update({ state: "", client: "", search: "" });

  return (
    <SearchContainer>
      <PageHeader
        title="Dispatches"
        // The height is reserved because the line changes the moment a filter is set, and a header
        // that jumps as you filter is a header you stop trusting to stay still.
        subtitle={
          <span className="block min-h-[18px]">
            {dispatches.data &&
              (filtering
                ? baseline.data
                  ? `${total.toLocaleString()} of ${baseline.data.total.toLocaleString()} match these filters`
                  : `${total.toLocaleString()} match these filters`
                : `${total.toLocaleString()} ${total === 1 ? "dispatch" : "dispatches"}, newest first`)}
          </span>
        }
        restricted={[
          "An operator sees every client's dispatches.",
          "A manager sees only the dispatches of the clients they manage, and the counts on this page are of those alone.",
          "Clip delivers what its clients hand over. A client's own records, such as a dispatch waiting for approval, stay with that client.",
        ]}
      />

      <SearchCard>
        <SearchToolbar>
          <SearchInput
            value={search}
            onChange={(value) => update({ search: value })}
            placeholder="Search by label, subject or dispatch id"
          />

          <SelectControl
            label="State"
            value={state}
            onChange={(value) => update({ state: value })}
            className="min-w-[170px]"
          >
            <option value="">State: any</option>
            {dispatchStates.map((value) => (
              <option key={value} value={value}>
                {stateText[value].label}
              </option>
            ))}
          </SelectControl>

          {choosesClient && (
            <SelectControl
              label="Client"
              value={client}
              onChange={(value) => update({ client: value })}
              className="max-w-[240px] min-w-[170px]"
            >
              <option value="">Client: all</option>
              {(clients.data ?? []).map((c) => (
                <option key={c.handle} value={c.handle}>
                  {c.name}
                </option>
              ))}
            </SelectControl>
          )}
        </SearchToolbar>

        <FilterChips chips={chips} onClearAll={clearAll} />

        {dispatches.isPending ? (
          <div className="p-4">
            <PageLoading />
          </div>
        ) : dispatches.isError ? (
          <div className="p-4">
            <PageError error={dispatches.error} onRetry={() => void dispatches.refetch()} />
          </div>
        ) : total === 0 ? (
          <SearchEmpty
            message={
              filtering ? "No dispatch matches these filters" : "No dispatch has been submitted yet"
            }
            onClearAll={filtering ? clearAll : undefined}
          />
        ) : (
          <GridScroller minWidth={1040}>
            <GridHeader columns={COLUMNS} />
            <GridBody>
              {dispatches.data.items.map((dispatch) => (
                <GridRow key={dispatch.dispatchId}>
                  <div className="min-w-0">
                    <Link
                      to={`/dispatches/${dispatch.dispatchId}`}
                      className="text-link block truncate font-medium hover:underline"
                    >
                      {dispatch.label ?? dispatch.subject ?? dispatch.dispatchId}
                    </Link>
                    <div className="text-muted-foreground truncate font-mono text-xs">
                      {dispatch.dispatchId}
                    </div>
                  </div>
                  <div className="truncate">{dispatch.clientName}</div>
                  <StateBadge state={dispatch.state} />
                  <span className="font-mono text-xs whitespace-nowrap">
                    {formatAbsolute(dispatch.sendAt ?? dispatch.createdAt)}
                  </span>
                  <div className="text-right font-mono">{count(dispatch.deliveryCount)}</div>
                  <StatusCounts counts={dispatch.deliveries} />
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
            isFetching={dispatches.isFetching}
            onPage={toPage}
          />
        )}
      </SearchCard>
    </SearchContainer>
  );
}
