import { useState } from "react";
import { Link, useParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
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
import { ConfirmDialog } from "@/components/ConfirmDialog";
import { EmptyState, PageError, PageLoading } from "@/components/PageState";
import { api, post, problemMessage } from "@/lib/api";
import { formatAbsolute, formatDate } from "@/lib/dates";
import type { Client, ClientKey, IssuedKey } from "@/lib/types";

/**
 * One client and its keys. A key is what lets a program send mail as the client, so only an
 * operator reaches this page.
 */
export function ClientPage() {
  const { handle = "" } = useParams();
  const queryClient = useQueryClient();
  const [issuing, setIssuing] = useState(false);
  const [revoking, setRevoking] = useState<ClientKey | null>(null);

  const clients = useQuery({
    queryKey: ["clients"],
    queryFn: () => api<Client[]>("/operator/clients"),
  });

  const keys = useQuery({
    queryKey: ["keys", handle],
    queryFn: () => api<ClientKey[]>(`/operator/clients/${encodeURIComponent(handle)}/keys`),
  });

  const revoke = useMutation({
    mutationFn: (key: ClientKey) =>
      post<ClientKey>(`/operator/clients/${encodeURIComponent(handle)}/keys/${key.prefix}/revoke`),
    onSuccess: () => {
      setRevoking(null);
      void queryClient.invalidateQueries({ queryKey: ["keys", handle] });
      void queryClient.invalidateQueries({ queryKey: ["clients"] });
    },
  });

  const client = clients.data?.find((c) => c.handle === handle);

  return (
    <PageContainer>
      <Link to="/clients" className="text-muted-foreground hover:text-foreground text-sm">
        <i className="fa-sharp fa-regular fa-arrow-left mr-1" aria-hidden="true" />
        Clients
      </Link>

      <PageHeader
        title={client?.name ?? handle}
        subtitle="The keys that let a program send mail as this client"
        actions={<Button onClick={() => setIssuing(true)}>Issue a key</Button>}
      />

      {keys.isPending ? (
        <PageLoading rows={3} />
      ) : keys.isError ? (
        <PageError error={keys.error} />
      ) : (
        <Card>
          <CardContent className="p-0">
            {keys.data.length === 0 ? (
              <EmptyState icon="fa-sharp fa-regular fa-key">This client has no keys</EmptyState>
            ) : (
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead>Key</TableHead>
                    <TableHead>Label</TableHead>
                    <TableHead>Issued</TableHead>
                    <TableHead>Last used</TableHead>
                    <TableHead className="text-right">
                      <span className="sr-only">Actions</span>
                    </TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {keys.data.map((key) => (
                    <TableRow
                      key={key.prefix}
                      className={key.revokedAt ? "text-muted-foreground" : undefined}
                    >
                      <TableCell className="font-mono text-xs">{key.prefix}</TableCell>
                      <TableCell>{key.label ?? "No label"}</TableCell>
                      <TableCell className="font-mono text-xs whitespace-nowrap">
                        {formatDate(key.createdAt)}
                      </TableCell>
                      <TableCell className="font-mono text-xs whitespace-nowrap">
                        {key.lastUsedAt ? formatAbsolute(key.lastUsedAt) : "Never"}
                      </TableCell>
                      <TableCell className="text-right">
                        {key.revokedAt ? (
                          <Badge variant="secondary">Revoked {formatDate(key.revokedAt)}</Badge>
                        ) : (
                          <Button
                            variant="outline"
                            size="sm"
                            onClick={() => {
                              revoke.reset();
                              setRevoking(key);
                            }}
                          >
                            Revoke
                          </Button>
                        )}
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            )}
          </CardContent>
        </Card>
      )}

      <ConfirmDialog
        open={revoking !== null}
        title={`Revoke key ${revoking?.prefix ?? ""}?`}
        confirm="Revoke key"
        destructive
        pending={revoke.isPending}
        error={revoke.error}
        onConfirm={() => revoking && revoke.mutate(revoking)}
        onClose={() => setRevoking(null)}
      >
        <p>
          Anything using the key labelled{" "}
          <span className="text-foreground font-medium">{revoking?.label ?? "with no label"}</span>{" "}
          is refused from its next request, and can no longer send mail as this client.
        </p>
        <p>A revoked key cannot be brought back. Issue a new one instead.</p>
      </ConfirmDialog>

      <IssueKeyDialog handle={handle} open={issuing} onClose={() => setIssuing(false)} />
    </PageContainer>
  );
}

/**
 * Asks for a label, then shows the new key once. Closing the dialog drops the key from the
 * page: Clip keeps only a hash of it, so there is no second look.
 */
function IssueKeyDialog({
  handle,
  open,
  onClose,
}: {
  handle: string;
  open: boolean;
  onClose: () => void;
}) {
  const queryClient = useQueryClient();
  const [label, setLabel] = useState("");
  const [copied, setCopied] = useState(false);

  const issue = useMutation({
    mutationFn: () =>
      api<IssuedKey>(`/operator/clients/${encodeURIComponent(handle)}/keys`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ label }),
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["keys", handle] });
      void queryClient.invalidateQueries({ queryKey: ["clients"] });
    },
  });

  const issued = issue.data;

  function close() {
    if (issue.isPending) return;
    setLabel("");
    setCopied(false);
    issue.reset();
    onClose();
  }

  async function copy(value: string) {
    await navigator.clipboard.writeText(value);
    setCopied(true);
  }

  return (
    <Dialog open={open} onOpenChange={(next) => !next && close()}>
      <DialogContent showClose={false}>
        {issued ? (
          <>
            <DialogHeader>
              <DialogTitle>Key {issued.summary.prefix} is ready</DialogTitle>
              <DialogDescription>
                This is the only time the key is shown. Store it before you close this, for example
                in your password manager.
              </DialogDescription>
            </DialogHeader>

            <div className="bg-muted rounded-lg p-3 font-mono text-xs break-all select-all">
              {issued.key}
            </div>

            <DialogFooter>
              <Button variant="outline" onClick={() => void copy(issued.key)}>
                <i
                  className={`fa-sharp fa-regular ${copied ? "fa-check" : "fa-copy"} mr-1`}
                  aria-hidden="true"
                />
                {copied ? "Copied" : "Copy key"}
              </Button>
              <Button onClick={close}>Done</Button>
            </DialogFooter>
          </>
        ) : (
          <form
            onSubmit={(event) => {
              event.preventDefault();
              issue.mutate();
            }}
            className="space-y-4"
          >
            <DialogHeader>
              <DialogTitle>Issue a key</DialogTitle>
              <DialogDescription>
                Name where it will be used, so it can be told apart from the others later.
              </DialogDescription>
            </DialogHeader>

            <div className="space-y-1.5">
              <label htmlFor="key-label" className="text-sm font-medium">
                Label
              </label>
              <Input
                id="key-label"
                value={label}
                maxLength={100}
                placeholder="Production web server"
                autoFocus
                onChange={(event) => setLabel(event.target.value)}
              />
            </div>

            {issue.error != null && (
              <div
                role="alert"
                className="border-danger/30 bg-danger/10 text-danger rounded-lg border px-3 py-2 text-sm"
              >
                {problemMessage(issue.error)}
              </div>
            )}

            <DialogFooter>
              <Button type="button" variant="outline" onClick={close} disabled={issue.isPending}>
                Go back
              </Button>
              <Button type="submit" disabled={issue.isPending || label.trim() === ""}>
                {issue.isPending ? "Working" : "Issue key"}
              </Button>
            </DialogFooter>
          </form>
        )}
      </DialogContent>
    </Dialog>
  );
}
