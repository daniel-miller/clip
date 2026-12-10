import { Link } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { PageHeader } from "@/components/ui/page-header";
import { PageError, PageLoading } from "@/components/PageState";
import {
  GridBody,
  GridHeader,
  GridRow,
  GridScroller,
  SearchCard,
  SearchContainer,
  SearchEmpty,
  type GridColumn,
} from "@/components/SearchPage";
import { useSession } from "@/hooks/useSession";
import { api } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import { count } from "@/lib/status";
import type { Client } from "@/lib/types";

const COLUMNS: GridColumn[] = [
  { key: "client", label: "Client" },
  { key: "domains", label: "Sending domains", width: "28%" },
  { key: "keys", label: "Active keys", align: "end", width: "130px" },
  { key: "lastUsed", label: "Key last used", width: "170px" },
  { key: "dispatches", label: "Dispatches", align: "end", width: "130px" },
];

// No toolbar and no pager: a deployment has a handful of clients, all of which fit on one screen.
export function ClientsPage() {
  const clients = useQuery({
    queryKey: ["clients"],
    queryFn: () => api<Client[]>("/operator/clients"),
  });

  // Keys are an operator's to issue and revoke, so only an operator is led to them.
  const isOperator = useSession().data?.isOperator ?? false;
  const total = clients.data?.length ?? 0;

  return (
    <SearchContainer>
      <PageHeader
        title="Clients"
        subtitle={
          <span className="block min-h-[18px]">
            {clients.data &&
              `${total.toLocaleString()} ${total === 1 ? "application sends" : "applications send"} through Clip`}
          </span>
        }
        restricted={[
          "An operator sees every client, and opens each to issue and revoke its keys.",
          "A manager sees only the clients they manage.",
        ]}
      />

      <SearchCard>
        {clients.isPending ? (
          <div className="p-4">
            <PageLoading rows={3} />
          </div>
        ) : clients.isError ? (
          <div className="p-4">
            <PageError error={clients.error} onRetry={() => void clients.refetch()} />
          </div>
        ) : total === 0 ? (
          <SearchEmpty message="No client has been added yet" />
        ) : (
          <GridScroller minWidth={900}>
            <GridHeader columns={COLUMNS} />
            <GridBody>
              {clients.data.map((client) => (
                <GridRow key={client.handle}>
                  <div className="min-w-0">
                    <div className="flex min-w-0 items-center gap-2">
                      {isOperator ? (
                        <Link
                          to={`/clients/${encodeURIComponent(client.handle)}`}
                          className="text-link truncate font-medium hover:underline"
                        >
                          {client.name}
                        </Link>
                      ) : (
                        <span className="truncate font-medium">{client.name}</span>
                      )}
                      {!client.isEnabled && (
                        <Badge variant="destructive" className="shrink-0">
                          Disabled
                        </Badge>
                      )}
                    </div>
                    <div className="text-muted-foreground truncate font-mono text-xs">
                      {client.handle}
                    </div>
                  </div>
                  <div className="min-w-0 font-mono text-xs">
                    {client.domains.length === 0
                      ? "None"
                      : client.domains.map((domain) => (
                          <div key={domain} className="truncate">
                            {domain}
                          </div>
                        ))}
                  </div>
                  <div className="text-right font-mono">{client.activeKeys}</div>
                  <span className="font-mono text-xs whitespace-nowrap">
                    {client.lastUsedAt ? formatAbsolute(client.lastUsedAt) : "Never"}
                  </span>
                  <div className="text-right font-mono">
                    <Link
                      to={`/dispatches?client=${encodeURIComponent(client.handle)}`}
                      className="text-link hover:underline"
                    >
                      {count(client.dispatches)}
                    </Link>
                  </div>
                </GridRow>
              ))}
            </GridBody>
          </GridScroller>
        )}
      </SearchCard>

      <p className="text-muted-foreground text-sm">
        {isOperator
          ? "Keys are issued and revoked on each client's page. Clients and their domains are managed from the command line on the server."
          : "Clients, domains and keys are managed by an operator."}
      </p>
    </SearchContainer>
  );
}
