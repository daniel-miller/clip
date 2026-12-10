import { Link } from "react-router";
import { Card } from "@/components/ui/card";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { cn } from "@/lib/cn";
import { count } from "@/lib/status";

/**
 * One number on the dashboard, with what it counts a question mark away. A card that links goes to
 * the list its number was counted from, so the number can be checked rather than taken on trust.
 */
export function MetricCard({
  label,
  value,
  to,
  hint,
  alarming = false,
}: {
  label: string;
  /** Undefined while the number is loading. */
  value?: number;
  to?: string;
  hint?: string;
  /** Whether anything above zero needs somebody's attention, which turns the number red. */
  alarming?: boolean;
}) {
  const display = value === undefined ? "-" : count(value);
  const alarm = alarming && (value ?? 0) > 0;

  return (
    <Card className="p-5">
      <div className="lm-eyebrow mb-1 flex items-center gap-1.5">
        {label}
        {hint && (
          <Tooltip>
            <TooltipTrigger
              aria-label={`What counts as ${label.toLowerCase()}`}
              className="text-muted-foreground/60 hover:text-foreground focus-visible:ring-primary rounded-full focus-visible:ring-2 focus-visible:outline-none"
            >
              <i className="fa-sharp fa-regular fa-circle-question" aria-hidden="true" />
            </TooltipTrigger>
            <TooltipContent className="w-60 font-normal tracking-normal normal-case">
              {hint}
            </TooltipContent>
          </Tooltip>
        )}
      </div>
      <div className={cn("text-3xl font-bold tabular-nums", alarm && "text-danger")}>
        {to && value !== undefined ? (
          <Link to={to} className={cn("hover:underline", alarm ? "text-danger" : "text-link")}>
            {display}
          </Link>
        ) : (
          display
        )}
      </div>
    </Card>
  );
}
