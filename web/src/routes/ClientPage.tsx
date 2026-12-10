import { useState } from "react";
import { Link, useParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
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
import { BackLink } from "@/components/BackLink";
import { ConfirmDialog } from "@/components/ConfirmDialog";
import { GroupCard } from "@/components/GroupCard";
import {
  PageError,
  PageFailed,
  PageLoading,
  PageSkeleton,
  RecordNotFound,
} from "@/components/PageState";
import {
  GridBody,
  GridHeader,
  GridRow,
  GridScroller,
  SearchCard,
  SearchEmpty,
  type GridColumn,
} from "@/components/SearchPage";
import { api, post, problemMessage } from "@/lib/api";
import { formatAbsolute, formatDate, formatRelative } from "@/lib/dates";
import { count, plural } from "@/lib/status";
import type { Client, ClientKey, IssuedKey } from "@/lib/types";

const KEY_COLUMNS: GridColumn[] = [
  { key: "key", label: "Key", width: "150px" },
  { key: "label", label: "Label" },
  { key: "issued", label: "Issued", width: "130px" },
  { key: "used", label: "Last used", width: "200px" },
  { key: "actions", align: "end", width: "200px" },
];

/** A value that is not there, said quietly so it does not read as data. */
function Absent({ children }: { children: React.ReactNode }) {
  return <span className="text-muted-foreground font-normal">{children}</span>;
}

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

  if (clients.isPending)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        <PageSkeleton />
      </PageContainer>
    );

  if (clients.isError)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        <PageFailed
          title="Couldn't load the client"
          back={<BackLink to="/clients">Clients</BackLink>}
          error={clients.error}
          onRetry={() => void clients.refetch()}
        />
      </PageContainer>
    );

  const client = clients.data.find((c) => c.handle === handle);

  if (!client)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        <RecordNotFound title="Client not found" back={<BackLink to="/clients">Clients</BackLink>}>
          No client has the handle <span className="font-mono">{handle}</span>.
        </RecordNotFound>
      </PageContainer>
    );

  return (
    <PageContainer width="full" className="max-w-[1100px]">
      <div className="space-y-1.5">
        <BackLink to="/clients">Clients</BackLink>
        <PageHeader
          title={
            <span className="flex flex-wrap items-center gap-2">
              {client.name}
              {!client.isEnabled && <Badge variant="secondary">Disabled</Badge>}
            </span>
          }
          subtitle={`${plural(client.activeKeys, "active key", "active keys")} · ${plural(client.domains.length, "sending domain", "sending domains")}`}
          actions={<Button onClick={() => setIssuing(true)}>Issue a key</Button>}
        />
      </div>

      <div className="grid items-start gap-4 lg:grid-cols-2">
        <GroupCard
          title="The client"
          fields={[
            { label: "Handle", value: <span className="font-mono">{client.handle}</span> },
            {
              label: "Status",
              value: client.isEnabled ? "Enabled" : "Disabled, every request it makes is refused",
            },
            {
              label: "Sending domains",
              value:
                client.domains.length === 0 ? (
                  <Absent>none</Absent>
                ) : (
                  client.domains.map((domain) => (
                    <span key={domain} className="block font-mono">
                      {domain}
                    </span>
                  ))
                ),
            },
            { label: "Active keys", value: count(client.activeKeys) },
            client.lastUsedAt
              ? {
                  label: "Key last used",
                  value: formatAbsolute(client.lastUsedAt),
                  sub: formatRelative(client.lastUsedAt),
                }
              : { label: "Key last used", value: <Absent>never</Absent> },
            {
              label: "Dispatches",
              value: (
                <Link
                  to={`/dispatches?client=${encodeURIComponent(client.handle)}`}
                  className="text-link hover:underline"
                >
                  {count(client.dispatches)}
                </Link>
              ),
            },
          ]}
        />
      </div>

      <section className="space-y-2">
        <h2 className="text-sm font-semibold">Keys</h2>

        {keys.isPending ? (
          <PageLoading rows={3} />
        ) : keys.isError ? (
          <PageError error={keys.error} onRetry={() => void keys.refetch()} />
        ) : (
          <SearchCard>
            {keys.data.length === 0 ? (
              <SearchEmpty message="This client has no keys" />
            ) : (
              <GridScroller minWidth={760}>
                <GridHeader columns={KEY_COLUMNS} />
                <GridBody>
                  {keys.data.map((key) => (
                    <GridRow
                      key={key.prefix}
                      className={key.revokedAt ? "text-muted-foreground" : undefined}
                    >
                      <span className="font-mono text-xs">{key.prefix}</span>
                      <div className="truncate">{key.label ?? <Absent>no label</Absent>}</div>
                      <span className="font-mono text-xs whitespace-nowrap">
                        {formatDate(key.createdAt)}
                      </span>
                      <span className="font-mono text-xs whitespace-nowrap">
                        {key.lastUsedAt ? formatAbsolute(key.lastUsedAt) : "Never"}
                      </span>
                      <div className="text-right">
                        {key.revokedAt ? (
                          <Badge variant="secondary" className="whitespace-nowrap">
                            Revoked {formatDate(key.revokedAt)}
                          </Badge>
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
                      </div>
                    </GridRow>
                  ))}
                </GridBody>
              </GridScroller>
            )}
          </SearchCard>
        )}
      </section>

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
