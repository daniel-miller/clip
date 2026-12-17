import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { ConfirmDialog } from "@/components/ConfirmDialog";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { api, problemMessage } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import type { ActiveCourier } from "@/lib/types";

const PATH = "/operator/couriers/active";

const SHREDDER = "shredder";

/** The address in `operator/ana@example.org`. */
function who(changedBy: string): string {
  return changedBy.replace(/^operator\//, "");
}

/**
 * Which courier carries the mail, chosen in place of the one configuration names.
 *
 * The API offers only couriers that reach no more people than configuration's, so the shredder
 * can stand in for Mailgun and Mailgun can only be put back. Each change is asked about first:
 * one shreds every message from the worker's next pass, and the other starts sending again.
 */
export function ActiveCourierChoice({ environment }: { environment: string }) {
  const queryClient = useQueryClient();
  const [asking, setAsking] = useState<string | null>(null);

  const choice = useQuery({
    queryKey: ["courier-choice"],
    queryFn: () => api<ActiveCourier>(PATH),
  });

  const change = useMutation({
    // Configuration's own courier is not a choice to keep: it is going back to configuration.
    mutationFn: (courier: string) =>
      courier === choice.data?.configured
        ? api<ActiveCourier>(PATH, { method: "DELETE" })
        : api<ActiveCourier>(PATH, {
            method: "PUT",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ courier }),
          }),
    onSuccess: (result) => {
      queryClient.setQueryData(["courier-choice"], result);
      // The settings, the couriers page and the dashboard's footer all name the courier.
      void queryClient.invalidateQueries({ queryKey: ["settings"] });
      void queryClient.invalidateQueries({ queryKey: ["couriers"] });
      setAsking(null);
    },
  });

  if (choice.isPending) return <span className="text-muted-foreground font-sans">Loading</span>;

  if (choice.isError)
    return (
      <span className="text-danger font-sans font-normal">{problemMessage(choice.error)}</span>
    );

  const c = choice.data;
  const chosen = c.changedBy !== null;

  // break-normal: the settings page breaks its values anywhere, which suits a long path and
  // splits a courier's name in the caption.
  return (
    <div className="flex flex-col items-end gap-1 break-normal">
      <Select
        value={c.active}
        disabled={c.choices.length < 2 || change.isPending}
        onValueChange={(next) => {
          if (next === c.active) return;
          change.reset();
          setAsking(next);
        }}
      >
        <SelectTrigger aria-label="Active courier" className="h-8 w-auto font-mono">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          {c.choices.map((courier) => (
            <SelectItem key={courier} value={courier} className="font-mono">
              {courier}
              {courier === c.configured && (
                <span className="text-muted-foreground font-sans font-normal"> (configured)</span>
              )}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>

      {chosen && (
        <span className="text-warning font-sans text-xs font-normal">
          Chosen by {who(c.changedBy!)} at {formatAbsolute(c.changedAt!)}, in place of{" "}
          <span className="font-mono">{c.configured}</span>
        </span>
      )}

      {!chosen && c.choices.length < 2 && (
        <span className="text-muted-foreground font-sans text-xs font-normal">
          Sending mail takes a configuration change
        </span>
      )}

      {asking === SHREDDER && (
        <ConfirmDialog
          open
          destructive
          title="Switch to the shredder?"
          confirm="Switch to the shredder"
          pending={change.isPending}
          error={change.error}
          onConfirm={() => change.mutate(asking)}
          onClose={() => setAsking(null)}
        >
          <p>
            From the worker&apos;s next pass, every message the {environment} environment is given
            is accepted and shredded, and none reaches anyone. A client that asks Clip before
            sending is told its mail reaches nobody.
          </p>
          <p>Shredded mail is not sent again when you switch back.</p>
        </ConfirmDialog>
      )}

      {asking !== null && asking !== SHREDDER && (
        <ConfirmDialog
          open
          title={`Switch back to ${asking}?`}
          confirm={`Switch back to ${asking}`}
          pending={change.isPending}
          error={change.error}
          onConfirm={() => change.mutate(asking)}
          onClose={() => setAsking(null)}
        >
          <p>
            From the worker&apos;s next pass, the {environment} environment sends its mail with{" "}
            {asking} again, to whoever its configuration lets it reach. Mail shredded in the
            meantime stays shredded.
          </p>
        </ConfirmDialog>
      )}
    </div>
  );
}
