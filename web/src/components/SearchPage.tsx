/**
 * The parts every list page is built from.
 *
 * What stays with the page: its columns, its filters, and its query. What lives here: how a
 * toolbar, a grid, an empty state, and a pager look, so the lists cannot drift apart.
 */
import { Children, Fragment, isValidElement, useEffect, useState, type ReactNode } from "react";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { PageContainer } from "@/components/ui/page-container";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { cn } from "@/lib/cn";
import { CONTROL_CLASS } from "@/lib/controls";

/**
 * Wider than a reading page and capped anyway. A grid of many columns needs the room; text running
 * the full width of a 4K monitor does not. Left-aligned like every other page, so the gap beside
 * the sidebar does not jump as you move between pages.
 */
export function SearchContainer({ children }: { children: ReactNode }) {
  return (
    <PageContainer width="full" className="max-w-[1500px]">
      {children}
    </PageContainer>
  );
}

/** The card that holds toolbar, grid, and pager as one surface. */
export function SearchCard({ children }: { children: ReactNode }) {
  return <Card className="overflow-hidden">{children}</Card>;
}

/** The filter row across the top of the card. */
export function SearchToolbar({ children }: { children: ReactNode }) {
  return (
    <div className="border-border flex flex-wrap items-center gap-2.5 border-b p-4">{children}</div>
  );
}

/** The search box, with the magnifier inside it rather than beside it. */
export function SearchInput({
  value,
  onChange,
  placeholder,
  label,
}: {
  value: string;
  onChange: (value: string) => void;
  placeholder: string;
  label?: string;
}) {
  return (
    <div className="relative min-w-[260px] flex-[1_1_320px]">
      <i
        className="fa-sharp fa-regular fa-magnifying-glass text-muted-foreground pointer-events-none absolute top-1/2 left-3 -translate-y-1/2 text-sm"
        aria-hidden="true"
      />
      <input
        type="search"
        value={value}
        onChange={(e) => onChange(e.target.value)}
        placeholder={placeholder}
        aria-label={label ?? placeholder}
        className={cn(CONTROL_CLASS, "w-full pl-9")}
      />
    </div>
  );
}

/**
 * Radix refuses an item whose value is the empty string, and "" is how every filter here says "no
 * filter", so the empty value travels through the Select as this token and is turned back on the
 * way out. The page never sees it.
 */
const NO_FILTER = "__all__";

interface SelectOption {
  value: string;
  label: ReactNode;
  disabled?: boolean;
}

/** The `<option>` elements among a SelectControl's children, through fragments and lists. */
function optionsOf(children: ReactNode): SelectOption[] {
  return Children.toArray(children).flatMap((child): SelectOption[] => {
    if (!isValidElement<{ value?: unknown; children?: ReactNode; disabled?: boolean }>(child))
      return [];
    if (child.type === Fragment) return optionsOf(child.props.children);
    if (child.type !== "option") return [];
    return [
      {
        value: String(child.props.value ?? ""),
        label: child.props.children,
        disabled: child.props.disabled,
      },
    ];
  });
}

/**
 * A toolbar select: Loom's Select, sized like the search box beside it.
 *
 * It takes `<option>` children, so a page lists its choices as plain markup. The width constraint
 * belongs on `className`, because the trigger is what the toolbar lays out.
 */
export function SelectControl({
  value,
  onChange,
  label,
  className,
  children,
}: {
  value: string;
  onChange: (value: string) => void;
  label: string;
  className?: string;
  children: ReactNode;
}) {
  return (
    <Select
      value={value === "" ? NO_FILTER : value}
      onValueChange={(next) => onChange(next === NO_FILTER ? "" : next)}
    >
      <SelectTrigger aria-label={label} className={cn(CONTROL_CLASS, "w-auto", className)}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {optionsOf(children).map((option) => (
          <SelectItem
            key={option.value}
            value={option.value === "" ? NO_FILTER : option.value}
            disabled={option.disabled}
          >
            {option.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  );
}

export interface FilterChip {
  key: string;
  label: string;
  clear: () => void;
}

/**
 * What is currently being asked for, and how to stop asking it.
 *
 * A filter set in a control at the top of a long page is out of sight by the time you read the
 * rows, and "no results" then reads as broken rather than as filtered. A typed search term is not
 * chipped: the box on the same screen already shows it. That makes `chips.length` too narrow a
 * test for "is anything filtered", so pages keep a `filtering` flag of chips plus the settled term.
 */
export function FilterChips({
  chips,
  onClearAll,
  count,
  order,
}: {
  chips: FilterChip[];
  onClearAll: () => void;
  /** How much the filters leave, for a page that says it here. The row then always shows. */
  count?: string;
  /** What order the rows are in, at the end of the row. */
  order?: string;
}) {
  if (chips.length === 0 && !count) return null;

  return (
    <div className="border-border bg-muted/40 flex flex-wrap items-center gap-2 border-b px-4 py-2.5">
      {count ? (
        <span role="status" className="text-foreground text-sm-minus font-medium tabular-nums">
          {count}
        </span>
      ) : (
        <span className="lm-eyebrow">Filters</span>
      )}
      {chips.map((chip) => (
        <button
          key={chip.key}
          type="button"
          onClick={chip.clear}
          title={`Remove filter: ${chip.label}`}
          className="border-primary/20 bg-primary/10 text-primary hover:bg-primary/15 flex max-w-[260px] items-center gap-1.5 rounded-md border px-2 py-1 text-xs font-medium transition-colors"
        >
          <span className="truncate">{chip.label}</span>
          <i className="fa-sharp fa-regular fa-xmark shrink-0 opacity-70" aria-hidden="true" />
        </button>
      ))}
      {chips.length > 0 && (
        <button
          type="button"
          onClick={onClearAll}
          className="text-muted-foreground hover:text-foreground text-xs underline"
        >
          Clear all
        </button>
      )}
      {order && <span className="text-muted-foreground text-sm-minus ml-auto">{order}</span>}
    </div>
  );
}

/**
 * The horizontal scroller around one semantic table. `table-fixed` takes column widths from the
 * header's <colgroup> rather than the widest cell, which is what lets `truncate` cells clip;
 * `minWidth` is the point past which the scroller takes over instead of squeezing the columns.
 */
export function GridScroller({
  minWidth,
  className,
  children,
}: {
  minWidth: number;
  className?: string;
  children: ReactNode;
}) {
  return (
    <div className="overflow-x-auto">
      <table className={cn("w-full table-fixed border-collapse", className)} style={{ minWidth }}>
        {children}
      </table>
    </div>
  );
}

export interface GridColumn {
  key: string;
  /** Omit for a column of row actions; it is named for screen readers alone. */
  label?: string;
  align?: "start" | "center" | "end";
  /** Any CSS length, applied to the column's <col>. Omit to share the remaining space. */
  width?: string;
  /** For a column that is not always there. Give GridRow the columns too, so its cells follow. */
  className?: string;
}

/**
 * The header row: plain labels under a <colgroup>. Sorting, where a list has it, is a select in
 * the toolbar, never a clickable heading.
 */
export function GridHeader({ columns }: { columns: GridColumn[] }) {
  return (
    <>
      <colgroup>
        {columns.map((c) => (
          <col
            key={c.key}
            className={c.className}
            style={c.width ? { width: c.width } : undefined}
          />
        ))}
      </colgroup>
      <thead className="border-border bg-muted/40 text-muted-foreground border-b text-sm font-medium">
        <tr>
          {columns.map((column) => (
            <th
              key={column.key}
              scope="col"
              className={cn(
                "h-10 px-4 font-medium",
                column.className,
                column.align === "end"
                  ? "text-right"
                  : column.align === "center"
                    ? "text-center"
                    : "text-left",
              )}
            >
              {column.label ?? <span className="sr-only">Actions</span>}
            </th>
          ))}
        </tr>
      </thead>
    </>
  );
}

export function GridBody({ children }: { children: ReactNode }) {
  return <tbody>{children}</tbody>;
}

/**
 * One row. Each top-level child becomes one <td>, so a page writes its cells positionally. A cell
 * that has nothing to show renders an empty element rather than nothing, or the column drops.
 */
export function GridRow({
  className,
  columns,
  children,
}: {
  className?: string;
  columns?: GridColumn[];
  children: ReactNode;
}) {
  const cells = Children.toArray(children);

  return (
    <tr
      className={cn(
        "border-border/60 hover:bg-muted/40 border-b transition-colors last:border-0",
        className,
      )}
    >
      {cells.map((cell, index) => (
        <td
          key={index}
          className={cn("px-4 py-3 align-middle text-sm", columns?.[index]?.className)}
        >
          {cell}
        </td>
      ))}
    </tr>
  );
}

/**
 * Nothing to show, and why. A filtered empty result and a genuinely empty list are different
 * facts, so the caller passes the message, and the clear action exists only when something is
 * filtered.
 */
export function SearchEmpty({ message, onClearAll }: { message: string; onClearAll?: () => void }) {
  return (
    <div className="p-8 text-center">
      <p className="text-muted-foreground text-sm">{message}</p>
      {onClearAll && (
        <Button variant="outline" size="sm" className="mt-3" onClick={onClearAll}>
          Clear all
        </Button>
      )}
    </div>
  );
}

/**
 * Where you are in the results, and how to move. The page box holds its own draft so a half-typed
 * number does not navigate on every keystroke; it commits on blur or Enter, and snaps back when
 * what was typed is not a number.
 */
export function Pager({
  page,
  totalPages,
  start,
  end,
  isFetching,
  onPage,
}: {
  page: number;
  totalPages: number;
  start: number;
  end: number;
  isFetching?: boolean;
  onPage: (page: number) => void;
}) {
  const [draft, setDraft] = useState(String(page));

  useEffect(() => {
    setDraft(String(page));
  }, [page]);

  function commit(value: string) {
    const parsed = Number.parseInt(value, 10);
    if (Number.isNaN(parsed)) {
      setDraft(String(page));
      return;
    }
    onPage(Math.min(Math.max(1, parsed), totalPages));
  }

  return (
    <div className="border-border text-muted-foreground flex flex-wrap items-center gap-3.5 border-t p-4 text-sm">
      <span>
        Showing {start.toLocaleString()}-{end.toLocaleString()}
        {isFetching && <span className="ml-2 opacity-70">refreshing...</span>}
      </span>

      <div className="ml-auto flex items-center gap-2">
        <Button
          variant="ghost"
          size="sm"
          onClick={() => onPage(Math.max(1, page - 1))}
          disabled={page <= 1}
        >
          Previous
        </Button>
        <span className="flex items-center gap-2">
          Page
          <input
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
            onBlur={(e) => commit(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === "Enter") commit(e.currentTarget.value);
            }}
            aria-label="Page number"
            inputMode="numeric"
            className={cn(CONTROL_CLASS, "h-8 w-14 px-2 text-center text-sm")}
          />
          of {totalPages.toLocaleString()}
        </span>
        <Button
          variant="ghost"
          size="sm"
          onClick={() => onPage(Math.min(totalPages, page + 1))}
          disabled={page >= totalPages}
        >
          Next
        </Button>
      </div>
    </div>
  );
}
