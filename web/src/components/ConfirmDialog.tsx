import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { problemMessage } from "@/lib/api";

/**
 * Asks before a change that sends mail or cannot be taken back. It stays open while the
 * change is made, and shows the reason in place when the API refuses.
 */
export function ConfirmDialog({
  open,
  title,
  children,
  confirm,
  dismiss = "Go back",
  destructive = false,
  pending,
  error,
  onConfirm,
  onClose,
}: {
  open: boolean;
  title: string;
  children: React.ReactNode;
  /** What the confirming button says: the action itself, never "OK". */
  confirm: string;
  dismiss?: string;
  destructive?: boolean;
  pending: boolean;
  error: unknown;
  onConfirm: () => void;
  onClose: () => void;
}) {
  return (
    <Dialog open={open} onOpenChange={(next) => !next && !pending && onClose()}>
      <DialogContent showClose={false}>
        <DialogHeader>
          <DialogTitle>{title}</DialogTitle>
          <DialogDescription asChild>
            <div className="text-muted-foreground space-y-2 text-sm">{children}</div>
          </DialogDescription>
        </DialogHeader>

        {error != null && (
          <div
            role="alert"
            className="border-danger/30 bg-danger/10 text-danger rounded-lg border px-3 py-2 text-sm"
          >
            {problemMessage(error)}
          </div>
        )}

        <DialogFooter>
          <Button variant="outline" onClick={onClose} disabled={pending}>
            {dismiss}
          </Button>
          <Button
            variant={destructive ? "destructive" : "default"}
            onClick={onConfirm}
            disabled={pending}
          >
            {pending ? "Working" : confirm}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
