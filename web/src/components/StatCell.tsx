import { Link } from "react-router";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { cn } from "@/lib/cn";
import { count } from "@/lib/status";

/**
 * One figure in a band of figures: a sentence-case label, the number, and a short note under it.
 *
 * A cell that links goes to the list its number was counted from, with the whole cell as the hit
 * area and a chevron to say so. A cell with nowhere to go has neither the chevron nor the hover,
 * so it does not look like something to click. The label is a plain label and not an eyebrow: an
 * eyebrow names a region of the page, and this names one number in it.
 */
export function StatCell({
  label,
  value,
  note,
  to,
  hint,
  tone,
  size = "md",
  swatch,
  className,
}: {
  label: string;
  /** A count, or words where there is nothing to count. Undefined while loading. */
  value?: number | string;
  /** One line under the value. A fragment, so no terminal period. */
  note?: string;
  to?: string;
  /** What the figure counts, behind an info mark, for a label that needs explaining. */
  hint?: string;
  /** Colours the value when it reports a state. A zero is always faded, whatever the tone. */
  tone?: "warning" | "danger";
  size?: "md" | "lg";
  /** A class for the small square before the label, which keys the figure to a bar segment. */
  swatch?: string;
  className?: string;
}) {
  const isNumber = typeof value === "number";
  const shown = value === undefined ? "-" : isNumber ? count(value) : value;

  const body = (
    <>
      <span className={cn("text-sm-minus flex items-center gap-1.5", hint && "pr-6")}>
        {swatch && <span aria-hidden="true" className={cn("size-2 shrink-0 rounded-xs", swatch)} />}
        {label}
      </span>
      <span
        className={cn(
          "text-foreground-strong mt-1 block font-semibold",
          isNumber || value === undefined
            ? cn("tabular-nums", size === "lg" ? "text-display" : "text-2xl")
            : "text-lg",
          value === 0 || value === undefined
            ? "text-foreground/40"
            : tone === "warning"
              ? "text-warning-strong"
              : tone === "danger" && "text-danger-strong",
        )}
      >
        {shown}
      </span>
      {note && <span className="text-muted-foreground mt-0.5 block text-xs">{note}</span>}
    </>
  );

  return (
    <div className={cn("relative", className)}>
      {to ? (
        <Link
          to={to}
          className="hover:bg-muted/60 focus-visible:ring-primary block h-full px-4 py-3 transition-colors focus-visible:ring-2 focus-visible:outline-none focus-visible:ring-inset"
        >
          {body}
          <i
            className="fa-sharp fa-regular fa-chevron-right text-muted-foreground/50 absolute right-4 bottom-3.5 text-xs"
            aria-hidden="true"
          />
        </Link>
      ) : (
        <div className="h-full px-4 py-3">{body}</div>
      )}

      {/* Beside the link and not inside it: a button within a link is neither one nor the other. */}
      {hint && (
        <Tooltip>
          <TooltipTrigger
            aria-label={`What counts as ${label.toLowerCase()}`}
            className="text-muted-foreground/60 hover:text-foreground focus-visible:ring-primary absolute top-3 right-4 rounded-full text-xs focus-visible:ring-2 focus-visible:outline-none"
          >
            <i className="fa-sharp fa-regular fa-circle-info" aria-hidden="true" />
          </TooltipTrigger>
          <TooltipContent className="w-60">{hint}</TooltipContent>
        </Tooltip>
      )}
    </div>
  );
}
