import { Card } from "@/components/ui/card";

export interface GroupField {
  label: string;
  value: React.ReactNode;
  /** The audit detail under the value - a time under a date. */
  sub?: string;
  /** The full value, for hover, when the display splits or shortens it. */
  title?: string;
}

/**
 * One group of related fields, label left and value right on one line, so a field list reads the
 * same on every page that has one.
 */
export function GroupCard({
  title,
  fields,
  note,
}: {
  title: string;
  fields: GroupField[];
  /** A sentence under the fields. Markup is allowed so a setting's name can be set in mono. */
  note?: React.ReactNode;
}) {
  return (
    <Card className="overflow-hidden">
      <div className="border-border bg-muted/30 border-b px-4 py-2.5">
        <h3 className="text-muted-foreground text-xs font-semibold tracking-wider uppercase">
          {title}
        </h3>
      </div>
      <div className="px-4 pt-1 pb-3">
        <dl>
          {fields.map((f) => (
            <div
              key={f.label}
              className="border-border/50 flex min-h-11 items-baseline justify-between gap-4 border-b py-2.5 last:border-0"
            >
              <dt className="text-muted-foreground shrink-0 text-sm">{f.label}</dt>
              <dd className="min-w-0 text-right" title={f.title}>
                <span className="block text-sm font-medium">{f.value}</span>
                {f.sub && (
                  <span className="text-muted-foreground block font-mono text-xs">{f.sub}</span>
                )}
              </dd>
            </div>
          ))}
        </dl>
        {note && <p className="text-muted-foreground pt-2.5 text-xs">{note}</p>}
      </div>
    </Card>
  );
}
