import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Card, CardContent } from "@/components/ui/card";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import { MessageFrame } from "@/components/MessageFrame";
import { EmptyState, PageError, PageLoading } from "@/components/PageState";
import { api } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import type { ShreddedFile, ShreddedList, ShreddedMessage } from "@/lib/types";

function ShreddedSheet({
  message,
  onClose,
}: {
  message: ShreddedMessage | null;
  onClose: () => void;
}) {
  const file = useQuery({
    queryKey: ["shredded", message?.name],
    queryFn: () => api<ShreddedFile>(`/operator/shredded/${message!.name}`),
    enabled: message !== null,
  });

  return (
    <Sheet open={message !== null} onOpenChange={(open) => !open && onClose()}>
      <SheetContent className="w-full overflow-y-auto sm:max-w-3xl">
        {message && (
          <div className="space-y-4">
            <SheetHeader>
              <SheetTitle>{message.subject ?? message.name}</SheetTitle>
              <SheetDescription>
                Shredded on {formatAbsolute(message.writtenAt)}. It was never sent.
              </SheetDescription>
            </SheetHeader>
            {file.isPending ? (
              <PageLoading rows={4} />
            ) : file.isError ? (
              <PageError error={file.error} />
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

export function ShreddedPage() {
  const [open, setOpen] = useState<ShreddedMessage | null>(null);

  const shredded = useQuery({
    queryKey: ["shredded"],
    queryFn: () => api<ShreddedList>("/operator/shredded?take=200"),
  });

  return (
    <PageContainer width="wide">
      <PageHeader
        title="Shredded mail"
        subtitle="Messages the shredder accepted and did not send, newest first"
      />

      {shredded.isPending ? (
        <PageLoading />
      ) : shredded.isError ? (
        <PageError error={shredded.error} />
      ) : (
        <>
          <p className="text-muted-foreground text-sm">
            {shredded.data.isWriting
              ? `The shredder keeps its newest ${shredded.data.keep} messages and removes the rest.`
              : "The shredder has no folder to write to here, so it only logs what it shreds."}
          </p>
          <Card>
            <CardContent className="p-0">
              {shredded.data.items.length === 0 ? (
                <EmptyState icon="fa-sharp fa-regular fa-scissors">
                  Nothing has been shredded
                </EmptyState>
              ) : (
                <Table>
                  <TableHeader>
                    <TableRow>
                      <TableHead>Subject</TableHead>
                      <TableHead>To</TableHead>
                      <TableHead>From</TableHead>
                      <TableHead>Shredded</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {shredded.data.items.map((message) => (
                      <TableRow key={message.name}>
                        <TableCell className="max-w-sm">
                          <button
                            type="button"
                            className="text-link text-left font-medium hover:underline"
                            onClick={() => setOpen(message)}
                          >
                            {message.subject ?? message.name}
                          </button>
                        </TableCell>
                        <TableCell>
                          {message.to}
                          {message.cc.length + message.bcc.length > 0 && (
                            <span className="text-muted-foreground text-xs">
                              {" "}
                              and {message.cc.length + message.bcc.length} copied
                            </span>
                          )}
                        </TableCell>
                        <TableCell className="text-sm">{message.from}</TableCell>
                        <TableCell className="font-mono text-xs whitespace-nowrap">
                          {formatAbsolute(message.writtenAt)}
                        </TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              )}
            </CardContent>
          </Card>
        </>
      )}

      <ShreddedSheet message={open} onClose={() => setOpen(null)} />
    </PageContainer>
  );
}
