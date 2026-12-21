import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { PageError, PageLoading } from "@/components/PageState";
import { api, problemMessage } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import { who } from "@/lib/status";
import type { AlwaysDeliverTag, Client, ClientAlwaysDeliver, MailReach } from "@/lib/types";

const MAX_TAG = 128;

function path(handle: string): string {
  return `/operator/clients/${encodeURIComponent(handle)}/always-deliver`;
}

/** Tags are matched without regard to case, as the API matches them. */
function same(a: string, b: string): boolean {
  return a.toLowerCase() === b.toLowerCase();
}

function has(tags: string[], tag: string): boolean {
  return tags.some((t) => same(t, tag));
}

/** What the tags do on this environment, in one sentence. */
const REACH_NOTE: Record<MailReach, string> = {
  allowed:
    "A dispatch of one message with one of these tags reaches whoever it is addressed to, even someone not on this environment's allow-list. A dispatch of more than one message is still shredded.",
  everyone:
    "This environment delivers every message to everyone it is addressed to, so these tags change nothing here.",
  nobody:
    "The shredder carries this environment's mail, so nothing is delivered, these tags included.",
};

/** Where a tag came from, said under it. */
function origin(tag: AlwaysDeliverTag): string {
  const when = tag.changedAt ? `, ${formatAbsolute(tag.changedAt)}` : "";
  if (tag.isRemoved) return `Default, removed by ${who(tag.changedBy ?? "")}${when}`;
  if (tag.isConfigured) return "Default, from configuration";
  return `Added by ${who(tag.changedBy ?? "")}${when}`;
}

/**
 * The tags of a client's mail that reach their recipient past the allow-list. Configuration
 * names the defaults; the client's managers and the operators add tags here and take defaults
 * away, from the worker's next pass.
 */
export function AlwaysDeliverPanel({ client }: { client: Client }) {
  const [editing, setEditing] = useState(false);

  const rules = useQuery({
    queryKey: ["always-deliver", client.handle],
    queryFn: () => api<ClientAlwaysDeliver>(path(client.handle)),
  });

  return (
    <Card className="overflow-hidden">
      <div className="border-border bg-muted/30 flex items-center justify-between gap-3 border-b px-4 py-1.5">
        <h3 className="lm-eyebrow">Always delivered</h3>
        <Button
          variant="ghost"
          size="sm"
          disabled={!rules.isSuccess}
          onClick={() => setEditing(true)}
        >
          Edit tags
        </Button>
      </div>

      <div className="px-4 pt-1 pb-3">
        {rules.isPending ? (
          <PageLoading rows={2} />
        ) : rules.isError ? (
          <PageError error={rules.error} onRetry={() => void rules.refetch()} />
        ) : (
          <>
            {rules.data.tags.length === 0 ? (
              <p className="text-muted-foreground py-2.5 text-sm">No tags</p>
            ) : (
              <ul>
                {rules.data.tags.map((tag) => (
                  <li
                    key={tag.tag}
                    className="border-border/50 flex min-h-11 items-baseline justify-between gap-4 border-b py-2.5 last:border-0"
                  >
                    <span
                      className={`min-w-0 font-mono text-sm font-medium break-words ${tag.isRemoved ? "text-muted-foreground line-through" : ""}`}
                    >
                      {tag.tag}
                    </span>
                    <span className="text-muted-foreground min-w-[40%] text-right text-xs">
                      {origin(tag)}
                    </span>
                  </li>
                ))}
              </ul>
            )}
            <p className="text-muted-foreground pt-2.5 text-xs">
              {REACH_NOTE[rules.data.mailReaches]}
            </p>
          </>
        )}
      </div>

      {editing && rules.isSuccess && (
        <EditTagsDialog client={client} rules={rules.data} onClose={() => setEditing(false)} />
      )}
    </Card>
  );
}

/**
 * Changes which tags are always delivered. Every tag in the list applies when saved: a default
 * left out is taken away, and the defaults alone leave no change behind.
 *
 * A save that makes a tag apply which does not apply now is asked about first, since it lets mail
 * reach real people the allow-list keeps it from. Mounted only while it is open, so it always
 * starts from the tags as they stand.
 */
function EditTagsDialog({
  client,
  rules,
  onClose,
}: {
  client: Client;
  rules: ClientAlwaysDeliver;
  onClose: () => void;
}) {
  const queryClient = useQueryClient();
  const inForce = rules.tags.filter((t) => !t.isRemoved).map((t) => t.tag);
  const defaults = rules.tags.filter((t) => t.isConfigured).map((t) => t.tag);
  const [tags, setTags] = useState(inForce);
  const [adding, setAdding] = useState("");
  const [confirming, setConfirming] = useState(false);

  const candidate = adding.trim();
  // Every tag the list has shown, so one taken away can be kept again before saving.
  const shown = [
    ...rules.tags.map((t) => t.tag),
    ...tags.filter(
      (t) =>
        !has(
          rules.tags.map((r) => r.tag),
          t,
        ),
    ),
  ];
  const widened = tags.filter((t) => !has(inForce, t));
  const narrowed = inForce.filter((t) => !has(tags, t));
  const unchanged = widened.length === 0 && narrowed.length === 0;
  const atDefaults = tags.length === defaults.length && defaults.every((t) => has(tags, t));

  const save = useMutation({
    mutationFn: () =>
      api<ClientAlwaysDeliver>(path(client.handle), {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ tags }),
      }),
    onSuccess: (saved) => {
      queryClient.setQueryData(["always-deliver", client.handle], saved);
      void queryClient.invalidateQueries({ queryKey: ["couriers"] });
      onClose();
    },
  });

  function close() {
    if (!save.isPending) onClose();
  }

  function addTag() {
    if (candidate === "" || has(tags, candidate)) return;
    setTags([...tags, candidate]);
    setAdding("");
  }

  function submit() {
    if (widened.length > 0 && !confirming) {
      save.reset();
      setConfirming(true);
      return;
    }
    save.mutate();
  }

  const error =
    save.error != null ? (
      <div
        role="alert"
        className="border-danger/30 bg-danger/10 text-danger rounded-lg border px-3 py-2 text-sm"
      >
        {problemMessage(save.error)}
      </div>
    ) : null;

  return (
    <Dialog open onOpenChange={(next) => !next && close()}>
      <DialogContent showClose={false}>
        {confirming ? (
          <div className="min-w-0 space-y-4">
            <DialogHeader>
              <DialogTitle>
                Deliver {widened.length === 1 ? "this tag" : "these tags"} past the allow-list?
              </DialogTitle>
              <DialogDescription asChild>
                <div className="space-y-2">
                  <p>
                    From the worker&apos;s next pass, a dispatch of one message from {client.name}{" "}
                    tagged{" "}
                    {widened.map((t, i) => (
                      <span key={t}>
                        {i > 0 && (i === widened.length - 1 ? " or " : ", ")}
                        <span className="text-foreground font-mono break-words">{t}</span>
                      </span>
                    ))}{" "}
                    reaches whoever it is addressed to, even someone not on the allow-list.
                  </p>
                  <p>
                    If the client sends a mailout one message at a time with this tag, every real
                    person in it gets the mail. Add only mail a person asks for themselves, such as
                    a password reset.
                  </p>
                </div>
              </DialogDescription>
            </DialogHeader>

            {error}

            <DialogFooter>
              <Button
                type="button"
                variant="outline"
                onClick={() => setConfirming(false)}
                disabled={save.isPending}
              >
                Go back
              </Button>
              <Button type="button" onClick={submit} disabled={save.isPending}>
                {save.isPending ? "Working" : "Deliver past the allow-list"}
              </Button>
            </DialogFooter>
          </div>
        ) : (
          <form
            onSubmit={(event) => {
              event.preventDefault();
              submit();
            }}
            className="min-w-0 space-y-4"
          >
            <DialogHeader>
              <DialogTitle>Edit always-delivered tags</DialogTitle>
              <DialogDescription>
                A dispatch of one message from {client.name} with one of these tags reaches its
                recipient whether or not the allow-list holds them. A change is in force from the
                worker&apos;s next pass.
              </DialogDescription>
            </DialogHeader>

            <div className="space-y-1.5">
              <span className="text-sm font-medium">Tags</span>
              {shown.length === 0 ? (
                <p className="text-muted-foreground text-sm">None</p>
              ) : (
                <ul className="border-border divide-border/50 divide-y rounded-lg border">
                  {shown.map((tag) => {
                    const kept = has(tags, tag);
                    const isDefault = has(defaults, tag);
                    return (
                      <li key={tag} className="flex items-center justify-between gap-3 px-3 py-1.5">
                        <span className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-1">
                          <span
                            className={`min-w-0 font-mono text-sm break-words ${kept ? "" : "text-muted-foreground line-through"}`}
                          >
                            {tag}
                          </span>
                          {isDefault && <Badge variant="secondary">Default</Badge>}
                          {!has(inForce, tag) && kept && <Badge variant="warning">New</Badge>}
                        </span>
                        <Button
                          type="button"
                          variant="ghost"
                          size="sm"
                          className="shrink-0"
                          onClick={() =>
                            setTags(kept ? tags.filter((t) => !same(t, tag)) : [...tags, tag])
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
                  aria-label="Tag to add"
                  value={adding}
                  maxLength={MAX_TAG}
                  placeholder="password-reset"
                  className="font-mono"
                  spellCheck={false}
                  autoCapitalize="none"
                  onChange={(event) => setAdding(event.target.value)}
                  onKeyDown={(event) => {
                    if (event.key !== "Enter") return;
                    event.preventDefault();
                    addTag();
                  }}
                />
                <Button
                  type="button"
                  variant="outline"
                  onClick={addTag}
                  disabled={candidate === "" || has(tags, candidate)}
                >
                  Add
                </Button>
              </div>
              <p className="text-muted-foreground text-xs">
                The tag the client puts on its dispatch, matched without regard to case
              </p>

              {widened.length > 0 && (
                <p className="text-warning text-xs">
                  A new tag lets mail reach people the allow-list keeps it from. You are asked
                  before it is saved.
                </p>
              )}
            </div>

            {error}

            <DialogFooter className="sm:justify-between">
              <Button
                type="button"
                variant="ghost"
                onClick={() => setTags(defaults)}
                disabled={save.isPending || atDefaults}
              >
                Restore defaults
              </Button>
              <span className="flex flex-col-reverse gap-2 sm:flex-row">
                <Button type="button" variant="outline" onClick={close} disabled={save.isPending}>
                  Go back
                </Button>
                <Button type="submit" disabled={save.isPending || unchanged}>
                  {save.isPending ? "Working" : "Save changes"}
                </Button>
              </span>
            </DialogFooter>
          </form>
        )}
      </DialogContent>
    </Dialog>
  );
}
