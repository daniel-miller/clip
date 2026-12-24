import { useState } from "react";
import { Link, useNavigate, useParams } from "react-router";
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
import { AlwaysDeliverPanel } from "@/components/AlwaysDeliverPanel";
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
import type { App, AppKey, IssuedKey } from "@/lib/types";

const KEY_COLUMNS: GridColumn[] = [
  { key: "key", label: "Key", width: "150px" },
  { key: "label", label: "Label" },
  { key: "issued", label: "Issued", width: "130px" },
  { key: "used", label: "Last used", width: "200px" },
  { key: "actions", align: "end", width: "250px" },
];

/** A value that is not there, said quietly so it does not read as data. */
function Absent({ children }: { children: React.ReactNode }) {
  return <span className="text-muted-foreground font-normal">{children}</span>;
}

/**
 * One app, the tags of its mail that are always delivered, and its keys. A key is what lets a
 * program send mail as the app.
 */
export function AppPage() {
  const { handle = "" } = useParams();
  const queryClient = useQueryClient();
  const [issuing, setIssuing] = useState(false);
  const [editing, setEditing] = useState(false);
  const [revoking, setRevoking] = useState<AppKey | null>(null);
  const [deleting, setDeleting] = useState<AppKey | null>(null);

  const apps = useQuery({
    queryKey: ["apps"],
    queryFn: () => api<App[]>("/operator/apps"),
  });

  const keys = useQuery({
    queryKey: ["keys", handle],
    queryFn: () => api<AppKey[]>(`/operator/apps/${encodeURIComponent(handle)}/keys`),
  });

  const revoke = useMutation({
    mutationFn: (key: AppKey) =>
      post<AppKey>(`/operator/apps/${encodeURIComponent(handle)}/keys/${key.prefix}/revoke`),
    onSuccess: () => {
      setRevoking(null);
      void queryClient.invalidateQueries({ queryKey: ["keys", handle] });
      void queryClient.invalidateQueries({ queryKey: ["apps"] });
    },
  });

  const remove = useMutation({
    mutationFn: (key: AppKey) =>
      api<void>(`/operator/apps/${encodeURIComponent(handle)}/keys/${key.prefix}`, {
        method: "DELETE",
      }),
    onSuccess: () => {
      setDeleting(null);
      void queryClient.invalidateQueries({ queryKey: ["keys", handle] });
    },
  });

  if (apps.isPending)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        <PageSkeleton />
      </PageContainer>
    );

  if (apps.isError)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        <PageFailed
          title="Couldn't load the app"
          back={<BackLink to="/apps">Apps</BackLink>}
          error={apps.error}
          onRetry={() => void apps.refetch()}
        />
      </PageContainer>
    );

  const app = apps.data.find((c) => c.handle === handle);

  if (!app)
    return (
      <PageContainer width="full" className="max-w-[1100px]">
        <RecordNotFound title="App not found" back={<BackLink to="/apps">Apps</BackLink>}>
          No app has the handle <span className="font-mono">{handle}</span>.
        </RecordNotFound>
      </PageContainer>
    );

  return (
    <PageContainer width="full" className="max-w-[1100px]">
      <div className="space-y-1.5">
        <BackLink to="/apps">Apps</BackLink>
        <PageHeader
          title={
            <span className="flex flex-wrap items-center gap-2">
              {app.name}
              {!app.isEnabled && <Badge variant="secondary">Disabled</Badge>}
            </span>
          }
          subtitle={`${plural(app.activeKeys, "active key", "active keys")} · ${plural(app.domains.length, "sending domain", "sending domains")}`}
          actions={
            <>
              <Button variant="outline" onClick={() => setEditing(true)}>
                Edit app
              </Button>
              <Button onClick={() => setIssuing(true)}>Issue a key</Button>
            </>
          }
        />
      </div>

      <div className="grid items-start gap-4 lg:grid-cols-2">
        <GroupCard
          title="App details"
          fields={[
            { label: "Handle", value: <span className="font-mono">{app.handle}</span> },
            {
              label: "Status",
              value: app.isEnabled ? "Enabled" : "Disabled, every request it makes is refused",
            },
            {
              label: "Sending domains",
              stacked: app.domains.length > 1,
              value:
                app.domains.length === 0 ? (
                  <Absent>none</Absent>
                ) : (
                  app.domains.map((domain) => (
                    <span key={domain} className="block font-mono">
                      {domain}
                    </span>
                  ))
                ),
            },
            { label: "Active keys", value: count(app.activeKeys) },
            app.lastUsedAt
              ? {
                  label: "Key last used",
                  value: formatAbsolute(app.lastUsedAt),
                  sub: formatRelative(app.lastUsedAt),
                }
              : { label: "Key last used", value: <Absent>never</Absent> },
            {
              label: "Mailouts",
              value: (
                <Link
                  to={`/mailouts?app=${encodeURIComponent(app.handle)}`}
                  className="text-link hover:underline"
                >
                  {count(app.mailouts)}
                </Link>
              ),
            },
          ]}
        />

        <AlwaysDeliverPanel app={app} />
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
              <SearchEmpty message="This app has no keys" />
            ) : (
              <GridScroller minWidth={810}>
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
                          <span className="inline-flex items-center gap-2">
                            <Badge variant="secondary" className="whitespace-nowrap">
                              Revoked {formatDate(key.revokedAt)}
                            </Badge>
                            <Button
                              variant="outline"
                              size="sm"
                              onClick={() => {
                                remove.reset();
                                setDeleting(key);
                              }}
                            >
                              Delete
                            </Button>
                          </span>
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
          is refused from its next request, and can no longer send mail as this app.
        </p>
        <p>A revoked key cannot be brought back. Issue a new one instead.</p>
      </ConfirmDialog>

      <ConfirmDialog
        open={deleting !== null}
        title={`Delete key ${deleting?.prefix ?? ""}?`}
        confirm="Delete key"
        destructive
        pending={remove.isPending}
        error={remove.error}
        onConfirm={() => deleting && remove.mutate(deleting)}
        onClose={() => setDeleting(null)}
      >
        <p>
          The revoked key labelled{" "}
          <span className="text-foreground font-medium">{deleting?.label ?? "with no label"}</span>{" "}
          is removed from this list, with the record of when it was issued, last used and revoked.
        </p>
        <p>This cannot be undone. Nothing can send with the key either way.</p>
      </ConfirmDialog>

      <IssueKeyDialog handle={handle} open={issuing} onClose={() => setIssuing(false)} />

      {editing && <EditAppDialog app={app} onClose={() => setEditing(false)} />}
    </PageContainer>
  );
}

const HANDLE_SHAPE = /^[a-z][a-z0-9-]*$/;

/**
 * Changes an app's name, handle and sending domains in one go.
 *
 * Mounted only while it is open, so it always starts from the app as it stands.
 */
function EditAppDialog({ app, onClose }: { app: App; onClose: () => void }) {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const [name, setName] = useState(app.name);
  const [handle, setHandle] = useState(app.handle);
  const [domains, setDomains] = useState(app.domains);
  const [adding, setAdding] = useState("");

  const newHandle = handle.trim();
  const renamed = newHandle !== app.handle;
  const removed = app.domains.filter((domain) => !domains.includes(domain));
  const candidate = adding.trim().toLowerCase();

  const save = useMutation({
    mutationFn: () =>
      api<App>(`/operator/apps/${encodeURIComponent(app.handle)}`, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          name,
          handle: newHandle,
          domains,
        }),
      }),
    onSuccess: (edited) => {
      // Put in place before the page asks for it by its new handle, so it is never "not found".
      queryClient.setQueryData<App[]>(["apps"], (list) =>
        list?.map((c) => (c.handle === app.handle ? edited : c)),
      );
      void queryClient.invalidateQueries({ queryKey: ["apps"] });
      onClose();
      if (edited.handle !== app.handle)
        void navigate(`/apps/${encodeURIComponent(edited.handle)}`, { replace: true });
    },
  });

  function close() {
    if (!save.isPending) onClose();
  }

  function addDomain() {
    if (candidate === "" || domains.includes(candidate)) return;
    setDomains([...domains, candidate].sort());
    setAdding("");
  }

  const unchanged =
    name.trim() === app.name &&
    !renamed &&
    domains.length === app.domains.length &&
    removed.length === 0;

  const invalid = name.trim() === "" || !HANDLE_SHAPE.test(newHandle);

  return (
    <Dialog open onOpenChange={(next) => !next && close()}>
      <DialogContent showClose={false}>
        <form
          onSubmit={(event) => {
            event.preventDefault();
            save.mutate();
          }}
          className="space-y-4"
        >
          <DialogHeader>
            <DialogTitle>Edit app</DialogTitle>
            <DialogDescription>
              A change is in force from the app&apos;s next request.
            </DialogDescription>
          </DialogHeader>

          <div className="space-y-1.5">
            <label htmlFor="app-name" className="text-sm font-medium">
              Name
            </label>
            <Input
              id="app-name"
              value={name}
              maxLength={100}
              autoFocus
              onChange={(event) => setName(event.target.value)}
            />
          </div>

          <div className="space-y-1.5">
            <label htmlFor="app-handle" className="text-sm font-medium">
              Handle
            </label>
            <Input
              id="app-handle"
              value={handle}
              maxLength={100}
              className="font-mono"
              spellCheck={false}
              autoCapitalize="none"
              onChange={(event) => setHandle(event.target.value)}
            />
            <p className="text-muted-foreground text-xs">
              Lowercase letters, digits and hyphens, starting with a letter
            </p>
            {renamed && (
              <p className="text-warning text-xs">
                The server&apos;s configuration names this handle for the app&apos;s default
                always-delivered tags. Rename it there too, or they stop applying to this app. Tags
                changed on this page follow the app.
              </p>
            )}
          </div>

          <div className="space-y-1.5">
            <span className="text-sm font-medium">Sending domains</span>
            {app.domains.length === 0 && domains.length === 0 ? (
              <p className="text-muted-foreground text-sm">None</p>
            ) : (
              <ul className="border-border divide-border/50 divide-y rounded-lg border">
                {[...new Set([...app.domains, ...domains])].sort().map((domain) => {
                  const kept = domains.includes(domain);
                  return (
                    <li
                      key={domain}
                      className="flex items-center justify-between gap-3 px-3 py-1.5"
                    >
                      <span className="min-w-0">
                        <span
                          className={`block truncate font-mono text-sm ${kept ? "" : "text-muted-foreground line-through"}`}
                        >
                          {domain}
                        </span>
                      </span>
                      <Button
                        type="button"
                        variant="ghost"
                        size="sm"
                        onClick={() =>
                          setDomains(
                            kept
                              ? domains.filter((d) => d !== domain)
                              : [...domains, domain].sort(),
                          )
                        }
                      >
                        {kept ? "Remove" : "Keep"}
                      </Button>
                    </li>
                  );
                })}
              </ul>
            )}

            <div className="flex gap-2">
              <Input
                aria-label="Domain to add"
                value={adding}
                maxLength={253}
                placeholder="mg.example.org"
                className="font-mono"
                spellCheck={false}
                autoCapitalize="none"
                onChange={(event) => setAdding(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key !== "Enter") return;
                  event.preventDefault();
                  addDomain();
                }}
              />
              <Button
                type="button"
                variant="outline"
                onClick={addDomain}
                disabled={candidate === "" || domains.includes(candidate)}
              >
                Add
              </Button>
            </div>

            {removed.length > 0 && (
              <p className="text-warning text-xs">
                Mail the app submits from{" "}
                {removed.length === 1 ? "a removed domain" : "the removed domains"} is refused from
                its next request.
              </p>
            )}
          </div>

          {save.error != null && (
            <div
              role="alert"
              className="border-danger/30 bg-danger/10 text-danger rounded-lg border px-3 py-2 text-sm"
            >
              {problemMessage(save.error)}
            </div>
          )}

          <DialogFooter>
            <Button type="button" variant="outline" onClick={close} disabled={save.isPending}>
              Go back
            </Button>
            <Button type="submit" disabled={save.isPending || unchanged || invalid}>
              {save.isPending ? "Working" : "Save changes"}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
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
      api<IssuedKey>(`/operator/apps/${encodeURIComponent(handle)}/keys`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ label }),
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["keys", handle] });
      void queryClient.invalidateQueries({ queryKey: ["apps"] });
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
