import { useState } from "react";
import { useSearchParams } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { PageHeader } from "@/components/ui/page-header";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import { MessageFrame } from "@/components/MessageFrame";
import { Fact, PageError, PageLoading } from "@/components/PageState";
import { ReasonLine } from "@/components/ReasonLine";
import {
  FilterChips,
  GridBody,
  GridHeader,
  GridRow,
  GridScroller,
  Pager,
  SearchCard,
  SearchContainer,
  SearchEmpty,
  SearchToolbar,
  SelectControl,
  type FilterChip,
  type GridColumn,
} from "@/components/SearchPage";
import { api, withQuery } from "@/lib/api";
import { PAGE_SIZE } from "@/lib/controls";
import { formatAbsolute } from "@/lib/dates";
import type { EventQueuePart, ShreddedFile, ShreddedList, ShreddedMessage } from "@/lib/types";

const COLUMNS: GridColumn[] = [
  { key: "subject", label: "Subject" },
  { key: "to", label: "To", width: "20%" },
  { key: "from", label: "From", width: "18%" },
  { key: "reason", label: "Reason", width: "28%" },
  { key: "shredded", label: "Shredded", width: "185px" },
];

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
            {message.reason && (
              <dl>
                <Fact label="Why it was shredded">
                  <ReasonLine reason={{ code: message.reason, detail: message.reasonDetail }} />
                </Fact>
              </dl>
            )}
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

export function ShreddedPage() {
  const [params, setParams] = useSearchParams();
  // The two parts of a queue's name, whatever this deployment calls them. They live in the
  // address, as on the events page, so a filtered list can be bookmarked and sent to someone.
  const queue1 = params.get("queue1") ?? "";
  const queue2 = params.get("queue2") ?? "";
  const filtering = Boolean(queue1 || queue2);
  const [open, setOpen] = useState<ShreddedMessage | null>(null);
  const [page, setPage] = useState(1);

  // Any change to what is asked for goes back to the first page.
  const update = (changes: Record<string, string>) => {
    setParams(
      (current) => {
        const next = new URLSearchParams(current);
        for (const [name, value] of Object.entries(changes)) {
          if (value) next.set(name, value);
          else next.delete(name);
        }
        return next;
      },
      { replace: true },
    );
    setPage(1);
  };

  // The parts of the senders' queue names, each a filter of its own, as on the events page.
  const queues = useQuery({
    queryKey: ["shredded", "queues"],
    queryFn: () => api<EventQueuePart[]>("/operator/shredded/queues"),
    staleTime: 5 * 60 * 1000,
  });
  const queueParts = [
    { param: "queue1", value: queue1, part: queues.data?.[0] },
    { param: "queue2", value: queue2, part: queues.data?.[1] },
  ].filter((x) => x.part && (x.part.values.length > 0 || x.value));

  // The shredder keeps only its newest 500, as many as one read asks for, so they come in one
  // read and are paged here.
  const shredded = useQuery({
    queryKey: ["shredded", "list", queue1, queue2],
    queryFn: () =>
      api<ShreddedList>(withQuery("/operator/shredded", { take: 500, queue1, queue2 })),
    placeholderData: keepPreviousData,
  });

  const items = shredded.data?.items ?? [];
  const total = items.length;
  const totalPages = Math.max(1, Math.ceil(total / PAGE_SIZE));
  // A refetch can leave fewer than the page being read; the last page there is stands in for it.
  const current = Math.min(page, totalPages);
  const start = total === 0 ? 0 : (current - 1) * PAGE_SIZE + 1;
  const end = Math.min(current * PAGE_SIZE, total);

  const chips: FilterChip[] = queueParts
    .filter((x) => x.value)
    .map((x) => ({
      key: x.param,
      label: `${x.part!.label}: ${x.value}`,
      clear: () => update({ [x.param]: "" }),
    }));

  const clearAll = () => update({ queue1: "", queue2: "" });

  return (
    <SearchContainer>
      <PageHeader
        title="Shredded mail"
        subtitle={
          <span className="block min-h-[18px]">
            {shredded.data &&
              (filtering
                ? `${total.toLocaleString()} match these filters`
                : `${total.toLocaleString()} ${total === 1 ? "message" : "messages"} accepted and not sent, newest first`)}
          </span>
        }
        restricted={[
          "An operator sees every shredded message, courier tests included.",
          "A manager sees only the shredded mail of the clients they manage.",
        ]}
      />

      <SearchCard>
        {queueParts.length > 0 && (
          <SearchToolbar>
            {queueParts.map(({ param, value, part }) => (
              <SelectControl
                key={param}
                label={part!.label}
                value={value}
                onChange={(next) => update({ [param]: next })}
                className="min-w-[170px]"
              >
                <option value="">{part!.label}: any</option>
                {[...new Set([...part!.values, ...(value ? [value] : [])])].map((option) => (
                  <option key={option} value={option}>
                    {option}
                  </option>
                ))}
              </SelectControl>
            ))}
          </SearchToolbar>
        )}

        <FilterChips chips={chips} onClearAll={clearAll} />

        {shredded.isPending ? (
          <div className="p-4">
            <PageLoading />
          </div>
        ) : shredded.isError ? (
          <div className="p-4">
            <PageError error={shredded.error} onRetry={() => void shredded.refetch()} />
          </div>
        ) : total === 0 ? (
          <SearchEmpty
            message={
              filtering ? "No shredded message matches these filters" : "Nothing has been shredded"
            }
            onClearAll={filtering ? clearAll : undefined}
          />
        ) : (
          <GridScroller minWidth={1040}>
            <GridHeader columns={COLUMNS} />
            <GridBody>
              {items.slice(start - 1, end).map((message) => (
                <GridRow key={message.name}>
                  <button
                    type="button"
                    className="text-link block max-w-full truncate text-left font-medium hover:underline"
                    onClick={() => setOpen(message)}
                  >
                    {message.subject ?? message.name}
                  </button>
                  <div className="truncate">
                    {message.to}
                    {message.cc.length + message.bcc.length > 0 && (
                      <span className="text-muted-foreground text-xs">
                        {" "}
                        and {message.cc.length + message.bcc.length} copied
                      </span>
                    )}
                  </div>
                  <div className="truncate">{message.from}</div>
                  <div>
                    {message.reason && (
                      <ReasonLine reason={{ code: message.reason, detail: message.reasonDetail }} />
                    )}
                  </div>
                  <span className="font-mono text-xs whitespace-nowrap">
                    {formatAbsolute(message.writtenAt)}
                  </span>
                </GridRow>
              ))}
            </GridBody>
          </GridScroller>
        )}

        {total > 0 && (
          <Pager
            page={current}
            totalPages={totalPages}
            start={start}
            end={end}
            isFetching={shredded.isFetching}
            onPage={setPage}
          />
        )}
      </SearchCard>

      {shredded.data && (
        <p className="text-muted-foreground text-sm">
          {shredded.data.isWriting
            ? `The shredder keeps its newest ${shredded.data.keep} messages and removes the rest.`
            : "The shredder has no folder to write to here, so it only logs what it shreds."}
        </p>
      )}

      <ShreddedSheet message={open} onClose={() => setOpen(null)} />
    </SearchContainer>
  );
}
