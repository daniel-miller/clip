import { useState } from "react";
import { CopyableId } from "@/components/ui/copyable-id";
import { cn } from "@/lib/cn";

export interface SystemIdentifier {
  label: string;
  value: string;
}

/**
 * The page-foot disclosure that keeps a record's machine identifiers out of sight until asked for.
 *
 * A detail page is read by people who want the record, not the ids behind it, so the identifiers
 * sit collapsed below everything else and open into one wrapping row of copyable mono chips. The
 * open state is local and resets on navigation, because a disclosure opened on one record should
 * not decide how the next record opens.
 */
export function SystemIdentifiers({ ids }: { ids: SystemIdentifier[] }) {
  const [open, setOpen] = useState(false);

  if (ids.length === 0) return null;

  return (
    <div className="flex flex-col gap-2.5">
      <button
        type="button"
        onClick={() => setOpen((o) => !o)}
        aria-expanded={open}
        className="text-muted-foreground hover:text-foreground focus-visible:ring-primary inline-flex w-fit items-center gap-2 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-none"
      >
        <i
          className={cn(
            "fa-sharp fa-regular w-2.5 text-xs transition-transform",
            open ? "fa-chevron-down" : "fa-chevron-right",
          )}
          aria-hidden="true"
        />
        <span>System identifiers</span>
      </button>
      {open && (
        <div className="flex flex-wrap items-center gap-x-5 gap-y-2.5 pl-[18px]">
          {ids.map((id) => (
            <CopyableId key={id.label} label={id.label} value={id.value} />
          ))}
        </div>
      )}
    </div>
  );
}
