import { cn } from "@/lib/cn";

export interface Segment<T> {
  value: T;
  label: string;
  /** Why this one cannot be picked just now. It is shown, and explained, but not offered. */
  unavailable?: string;
}

/** A few choices side by side with one of them in force, where a select would hide the others. */
export function SegmentedControl<T extends string | number>({
  label,
  segments,
  value,
  onChange,
}: {
  label: string;
  segments: Segment<T>[];
  value: T;
  onChange: (value: T) => void;
}) {
  return (
    <div role="group" aria-label={label} className="bg-muted inline-flex rounded-lg p-[3px]">
      {segments.map((segment) => (
        <button
          key={segment.value}
          type="button"
          aria-pressed={value === segment.value}
          disabled={segment.unavailable !== undefined}
          title={segment.unavailable}
          onClick={() => onChange(segment.value)}
          className={cn(
            "focus-visible:ring-primary rounded-md px-3 py-1 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-none disabled:opacity-60",
            value === segment.value
              ? "bg-card text-foreground-strong shadow-sm"
              : "text-muted-foreground enabled:hover:text-foreground",
          )}
        >
          {segment.label}
        </button>
      ))}
    </div>
  );
}
