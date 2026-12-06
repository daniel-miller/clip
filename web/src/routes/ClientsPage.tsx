import { Link } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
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
import { EmptyState, PageError, PageLoading } from "@/components/PageState";
import { useSession } from "@/hooks/useSession";
import { api } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import { count } from "@/lib/status";
import type { Client } from "@/lib/types";

export function ClientsPage() {
  const clients = useQuery({
    queryKey: ["clients"],
    queryFn: () => api<Client[]>("/operator/clients"),
  });

  // Keys are an operator's to issue and revoke, so only an operator is led to them.
  const isOperator = useSession().data?.isOperator ?? false;

  return (
    <PageContainer>
      <PageHeader
        title="Clients"
        subtitle="The applications that send through Clip, and the domains each may send from"
      />

      {clients.isPending ? (
        <PageLoading rows={3} />
      ) : clients.isError ? (
        <PageError error={clients.error} />
      ) : (
        <Card>
          <CardContent className="p-0">
            {clients.data.length === 0 ? (
              <EmptyState icon="fa-sharp fa-regular fa-key">
                No client has been added yet
              </EmptyState>
            ) : (
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead>Client</TableHead>
                    <TableHead>Sending domains</TableHead>
                    <TableHead className="text-right">Active keys</TableHead>
                    <TableHead>Key last used</TableHead>
                    <TableHead className="text-right">Dispatches</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {clients.data.map((client) => (
                    <TableRow key={client.handle}>
                      <TableCell>
                        {isOperator ? (
                          <Link
                            to={`/clients/${encodeURIComponent(client.handle)}`}
                            className="text-link font-medium hover:underline"
                          >
                            {client.name}
                          </Link>
                        ) : (
                          <span className="font-medium">{client.name}</span>
                        )}{" "}
                        {!client.isEnabled && <Badge variant="destructive">Disabled</Badge>}
                        <div className="text-muted-foreground font-mono text-xs">
                          {client.handle}
                        </div>
                      </TableCell>
                      <TableCell className="font-mono text-xs">
                        {client.domains.length === 0
                          ? "None"
                          : client.domains.map((domain) => <div key={domain}>{domain}</div>)}
                      </TableCell>
                      <TableCell className="text-right font-mono">{client.activeKeys}</TableCell>
                      <TableCell className="font-mono text-xs whitespace-nowrap">
                        {client.lastUsedAt ? formatAbsolute(client.lastUsedAt) : "Never"}
                      </TableCell>
                      <TableCell className="text-right font-mono">
                        <Link
                          to={`/?client=${encodeURIComponent(client.handle)}`}
                          className="text-link hover:underline"
                        >
                          {count(client.dispatches)}
                        </Link>
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            )}
          </CardContent>
        </Card>
      )}

      <p className="text-muted-foreground text-sm">
        {isOperator
          ? "Keys are issued and revoked on each client's page. Clients and their domains are managed from the command line on the server."
          : "Clients, domains and keys are managed by an operator."}
      </p>
    </PageContainer>
  );
}
