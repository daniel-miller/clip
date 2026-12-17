import { Badge } from "@/components/ui/badge";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { count, stateText, statusText } from "@/lib/status";
import { deliveryStatuses, type DeliveryStatus, type DispatchState } from "@/lib/types";

export function StateBadge({ state }: { state: DispatchState }) {
  const text = stateText[state] ?? { label: state, tone: "outline" as const, meaning: "" };

  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <Badge variant={text.tone}>{text.label}</Badge>
      </TooltipTrigger>
      {text.meaning && <TooltipContent>{text.meaning}</TooltipContent>}
    </Tooltip>
  );
}

export function StatusBadge({ status, total }: { status: DeliveryStatus; total?: number }) {
  const text = statusText[status] ?? { label: status, tone: "outline" as const, meaning: "" };

  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <Badge variant={text.tone}>
          {total !== undefined && <span className="font-mono">{count(total)}</span>}
          {total !== undefined ? text.label.toLowerCase() : text.label}
        </Badge>
      </TooltipTrigger>
      {text.meaning && <TooltipContent>{text.meaning}</TooltipContent>}
    </Tooltip>
  );
}

/** One badge per status that has any deliveries, in the order a delivery moves through them. */
export function StatusCounts({ counts }: { counts: Partial<Record<DeliveryStatus, number>> }) {
  const present = deliveryStatuses.filter((status) => (counts[status] ?? 0) > 0);

  if (present.length === 0) return <span className="text-muted-foreground text-sm">None</span>;

  return (
    <span className="flex flex-wrap gap-1">
      {present.map((status) => (
        <StatusBadge key={status} status={status} total={counts[status]} />
      ))}
    </span>
  );
}
