import { Card, CardTitle } from "@/components/ui/card";
import { cn } from "@/lib/cn";

export interface GroupField {
  label: string;
  value: React.ReactNode;
  /** The audit detail under the value - a time under a date. */
  sub?: string;
  /** The full value, for hover, when the display splits or shortens it. */
  title?: string;
  /** Puts the label above the value, both at the left, for a value that is a list. */
  stacked?: boolean;
}

/** A card's heading, with room beside it for a link or a button. */
export function CardHeading({
  title,
  hover,
  children,
}: {
  title: string;
  /** Shown on hover, such as the machine name behind a display name. */
  hover?: string;
  children?: React.ReactNode;
}) {
  return (
    <div className="flex flex-wrap items-baseline gap-x-2 gap-y-1">
      <CardTitle className="text-base leading-none" title={hover}>
        <h2>{title}</h2>
      </CardTitle>
      {children}
    </div>
  );
}

/**
 * One group of related fields, label left and value right on one line, so a field list reads the
 * same on every page that has one.
 */
export function GroupCard({
  title,
  hover,
  action,
  description,
  fields,
  note,
}: {
  title: string;
  /** Shown on hovering the title. */
  hover?: string;
  /** A small link beside the title. */
  action?: React.ReactNode;
  /** What the card is about, between the title and the fields. */
  description?: React.ReactNode;
  fields: GroupField[];
  /** A sentence under the fields. Markup is allowed so a setting's name can be set in mono. */
  note?: React.ReactNode;
}) {
  return (
    <Card className="px-4 pt-4 pb-3">
      <CardHeading title={title} hover={hover}>
        {action}
      </CardHeading>
      {description && <div className="mt-2 space-y-1.5">{description}</div>}
      <dl className="mt-1.5">
        {fields.map((f) => (
          <div
            key={f.label}
            className={cn(
              "border-border/50 border-b py-2.5 last:border-0",
              f.stacked ? "space-y-1" : "flex min-h-11 items-baseline justify-between gap-4",
            )}
          >
            <dt className="text-muted-foreground shrink-0 text-sm">{f.label}</dt>
            <dd className={cn("min-w-0", !f.stacked && "text-right")} title={f.title}>
              <span className="block text-sm font-medium">{f.value}</span>
              {f.sub && (
                <span className="text-muted-foreground block font-mono text-xs">{f.sub}</span>
              )}
            </dd>
          </div>
        ))}
      </dl>
      {note && <p className="text-muted-foreground pt-2.5 text-xs">{note}</p>}
    </Card>
  );
}
