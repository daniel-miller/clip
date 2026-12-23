import { useRef } from "react";
import { Link } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { MessageFrame } from "@/components/MessageFrame";
import { Fact, PageError, PageLoading } from "@/components/PageState";
import { ReasonLine } from "@/components/ReasonLine";
import { Button } from "@/components/ui/button";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import { api } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import type { ShreddedFile, ShreddedMessage } from "@/lib/types";

function Unknown({ children }: { children: React.ReactNode }) {
  return <span className="text-muted-foreground">{children}</span>;
}

/** One shredded message in a side panel, and the way through the rest of its dispatch. */
export function ShreddedSheet({
  message,
  siblings,
  onOpen,
  onClose,
}: {
  message: ShreddedMessage | null;
  /** The messages of its dispatch in the order they are listed, this one among them. */
  siblings: ShreddedMessage[];
  onOpen: (message: ShreddedMessage) => void;
  onClose: () => void;
}) {
  const opener = useRef<HTMLElement | null>(null);
  const file = useQuery({
    queryKey: ["shredded", message?.name],
    queryFn: () => api<ShreddedFile>(`/operator/shredded/${message!.name}`),
    enabled: message !== null,
  });
  const at = siblings.findIndex((m) => m.name === message?.name);

  return (
    <Sheet open={message !== null} onOpenChange={(open) => !open && onClose()}>
      <SheetContent
        className="w-full overflow-y-auto sm:max-w-3xl"
        // The panel has no trigger of its own for focus to go back to, so the subject that was
        // selected is remembered here.
        onOpenAutoFocus={() => (opener.current = document.activeElement as HTMLElement | null)}
        onCloseAutoFocus={(event) => {
          event.preventDefault();
          opener.current?.focus();
        }}
      >
        {message && (
          <div className="space-y-4">
            <SheetHeader className="pr-8">
              <SheetTitle>{message.subject ?? message.name}</SheetTitle>
              <SheetDescription>
                Shredded on {formatAbsolute(message.writtenAt)}. It was never sent.
              </SheetDescription>
            </SheetHeader>
            {siblings.length > 1 && (
              <div className="flex items-center gap-2">
                <Button
                  variant="outline"
                  size="sm"
                  disabled={at <= 0}
                  onClick={() => onOpen(siblings[at - 1])}
                >
                  Previous
                </Button>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={at >= siblings.length - 1}
                  onClick={() => onOpen(siblings[at + 1])}
                >
                  Next
                </Button>
                <span className="text-muted-foreground text-sm tabular-nums" aria-live="polite">
                  Message {at + 1} of {siblings.length} in this dispatch
                </span>
              </div>
            )}
            <dl className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <Fact label="To">
                {message.to ?? <Unknown>Not known</Unknown>}
                {message.cc.length > 0 && <div>Cc: {message.cc.join(", ")}</div>}
                {message.bcc.length > 0 && <div>Bcc: {message.bcc.join(", ")}</div>}
              </Fact>
              <Fact label="From">{message.from ?? <Unknown>Not known</Unknown>}</Fact>
              <Fact label="App">
                {message.client ? (
                  <Link
                    to={`/apps/${encodeURIComponent(message.client)}`}
                    className="text-link font-mono hover:underline"
                  >
                    {message.client}
                  </Link>
                ) : (
                  <Unknown>Not known</Unknown>
                )}
              </Fact>
              {message.tag && (
                <Fact label="Tag">
                  <span className="font-mono">{message.tag}</span>
                </Fact>
              )}
              {message.dispatchId && (
                <Fact label="Dispatch">
                  <Link
                    to={`/dispatches/${message.dispatchId}`}
                    className="text-link font-mono hover:underline"
                  >
                    {message.dispatchId}
                  </Link>
                </Fact>
              )}
              <Fact label="Why it was shredded">
                {message.reason ? (
                  <ReasonLine reason={{ code: message.reason, detail: message.reasonDetail }} />
                ) : (
                  <Unknown>Not recorded</Unknown>
                )}
              </Fact>
            </dl>
            {file.isPending ? (
              <PageLoading rows={4} />
            ) : file.isError ? (
              <PageError error={file.error} onRetry={() => void file.refetch()} />
            ) : (
              <MessageFrame
                html={file.data.html}
                title={`Shredded message ${message.name}`}
                className="h-[70vh]"
              />
            )}
          </div>
        )}
      </SheetContent>
    </Sheet>
  );
}
