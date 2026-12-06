import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ConfirmDialog";
import { post, problemMessage } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import { canSend, plural } from "@/lib/status";
import type { Dispatch, RetryResult } from "@/lib/types";

type Action = "hold" | "release" | "cancel" | "retry";

/**
 * What an operator can do to a whole dispatch. Holding is undone by releasing, so it is not
 * asked about. The others send mail or cannot be taken back, so they are.
 */
export function DispatchActions({
  dispatch,
  onNotice,
}: {
  dispatch: Dispatch;
  /** Says in a line what a change did, or why it was refused. */
  onNotice: (notice: { text: string; failed?: boolean }) => void;
}) {
  const queryClient = useQueryClient();
  const [asking, setAsking] = useState<Exclude<Action, "hold"> | null>(null);

  const change = useMutation({
    mutationFn: async (action: Action) => {
      const path = `/operator/dispatches/${dispatch.dispatchId}/${action}`;

      if (action === "retry") return post<RetryResult>(path);
      return { retried: 0, dispatch: await post<Dispatch>(path) };
    },
    onSuccess: (result, action) => {
      queryClient.setQueryData(["dispatch", dispatch.dispatchId], result.dispatch);
      void queryClient.invalidateQueries({ queryKey: ["deliveries", dispatch.dispatchId] });
      void queryClient.invalidateQueries({ queryKey: ["dispatches"] });
      setAsking(null);

      onNotice({
        text:
          action === "hold"
            ? "Dispatch held"
            : action === "release"
              ? "Dispatch released"
              : action === "cancel"
                ? "Dispatch cancelled"
                : result.retried > 0
                  ? `${plural(result.retried, "recipient", "recipients")} back in the queue`
                  : "Nothing to send again. Every failure here is mail the courier accepted and later bounced.",
      });
    },
    // A change that is asked about shows its failure in the dialog. Holding has no dialog.
    onError: (error, action) => {
      if (action === "hold") onNotice({ text: problemMessage(error), failed: true });
    },
  });

  const waiting = dispatch.deliveries.pending ?? 0;
  const unsent = (dispatch.deliveries.failed ?? 0) + (dispatch.deliveries.rejected ?? 0);
  const later = dispatch.sendAt !== null && new Date(dispatch.sendAt) > new Date();

  function ask(action: Exclude<Action, "hold">) {
    change.reset();
    setAsking(action);
  }

  const dialog = {
    open: asking !== null,
    pending: change.isPending,
    error: change.error,
    onClose: () => setAsking(null),
    onConfirm: () => asking && change.mutate(asking),
  };

  return (
    <>
      {dispatch.state === "ready" && (
        <Button variant="outline" onClick={() => change.mutate("hold")} disabled={change.isPending}>
          <i className="fa-sharp fa-regular fa-pause" aria-hidden="true" />
          Hold
        </Button>
      )}

      {dispatch.state === "held" && (
        <Button onClick={() => ask("release")}>
          <i className="fa-sharp fa-regular fa-play" aria-hidden="true" />
          Release
        </Button>
      )}

      {canSend(dispatch) && unsent > 0 && (
        <Button variant="outline" onClick={() => ask("retry")}>
          <i className="fa-sharp fa-regular fa-rotate-right" aria-hidden="true" />
          Send failures again
        </Button>
      )}

      {(dispatch.state === "open" || dispatch.state === "ready" || dispatch.state === "held") && (
        <Button variant="outline" className="text-danger" onClick={() => ask("cancel")}>
          <i className="fa-sharp fa-regular fa-ban" aria-hidden="true" />
          Cancel dispatch
        </Button>
      )}

      {asking === "release" && (
        <ConfirmDialog {...dialog} title="Release this dispatch?" confirm="Release">
          <p>
            {waiting === 0
              ? "No recipient is still waiting, so nothing more is sent."
              : later
                ? `${plural(waiting, "recipient is", "recipients are")} still waiting, and the message goes to them at ${formatAbsolute(dispatch.sendAt!)}.`
                : `${plural(waiting, "recipient is", "recipients are")} still waiting, and the message goes to them now.`}
          </p>
        </ConfirmDialog>
      )}

      {asking === "cancel" && (
        <ConfirmDialog
          {...dialog}
          title="Cancel this dispatch?"
          confirm="Cancel dispatch"
          dismiss="Keep dispatch"
          destructive
        >
          <p>
            {waiting === 0
              ? "No recipient is waiting at this moment."
              : `${plural(waiting, "recipient", "recipients")} still waiting will never be sent this message.`}
          </p>
          <p>
            Mail that has already gone is not recalled, and a cancelled dispatch cannot be started
            again.
          </p>
        </ConfirmDialog>
      )}

      {asking === "retry" && (
        <ConfirmDialog {...dialog} title="Send the failures again?" confirm="Send again">
          <p>
            Recipients whose mail failed or was rejected before the courier took it go back in the
            queue and are tried again from the start.
          </p>
          <p>
            Mail the courier accepted and later bounced is left alone. Open a recipient to send
            theirs again.
          </p>
        </ConfirmDialog>
      )}
    </>
  );
}
