import { Link } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { Card } from "@/components/ui/card";
import { PageError, PageLoading } from "@/components/PageState";
import { api } from "@/lib/api";
import { formatDate } from "@/lib/dates";
import { who } from "@/lib/status";
import type { AlwaysDeliverTag, Couriers } from "@/lib/types";

/** One kind of mail and the values that make it so, under a column's heading. */
function Kind({ title, children }: { title: string; children?: React.ReactNode }) {
  return (
    <li className="space-y-1">
      <p className="text-sm">{title}</p>
      {children}
    </li>
  );
}

function Entries({ values }: { values: string[] }) {
  return (
    <ul className="pl-4">
      {values.map((value) => (
        <li key={value} className="font-mono text-sm">
          {value}
        </li>
      ))}
    </ul>
  );
}

function Rules({ rules }: { rules: AlwaysDeliverTag[] }) {
  if (rules.length === 0)
    return (
      <p className="text-muted-foreground pl-4 text-sm">No client has an always-delivered tag</p>
    );

  return (
    <ul className="pl-4">
      {rules.map((rule) => (
        <li key={`${rule.client} ${rule.tag}`} className="text-sm">
          <Link
            to={`/clients/${encodeURIComponent(rule.client)}`}
            className="text-link font-mono hover:underline"
          >
            {rule.client}
          </Link>{" "}
          tagged <span className="font-mono">{rule.tag}</span>
          {!rule.isConfigured && rule.changedBy && (
            <span className="text-muted-foreground text-xs">
              {" "}
              added by {who(rule.changedBy)}
              {rule.changedAt && ` on ${formatDate(rule.changedAt)}`}
            </span>
          )}
        </li>
      ))}
    </ul>
  );
}

function Column({
  tone,
  label,
  children,
}: {
  tone: "success" | "destructive";
  label: string;
  children: React.ReactNode;
}) {
  return (
    <div className="space-y-2.5">
      <Badge variant={tone}>{label}</Badge>
      <ul className="space-y-3">{children}</ul>
    </div>
  );
}

/**
 * Which messages this environment delivers and which it shreds, decided in the order the
 * courier decides them: the courier in force, then the allowed recipients, then the
 * always-delivered tags.
 */
export function AllowListPanel() {
  const couriers = useQuery({
    queryKey: ["couriers"],
    queryFn: () => api<Couriers>("/operator/couriers"),
  });

  return (
    <Card className="overflow-hidden">
      <div className="border-border bg-muted/30 border-b px-4 py-2.5">
        <h2 className="text-sm font-semibold">Allow list</h2>
      </div>
      <div className="px-4 py-3">
        {couriers.isPending ? (
          <PageLoading rows={3} />
        ) : couriers.isError ? (
          <PageError error={couriers.error} onRetry={() => void couriers.refetch()} />
        ) : (
          <Outcomes couriers={couriers.data} />
        )}
      </div>
    </Card>
  );
}

function Outcomes({ couriers: c }: { couriers: Couriers }) {
  const listed = c.allowedRecipients.length > 0;

  if (c.active !== "mailgun")
    return (
      <div className="space-y-3">
        <p className="text-sm">
          The shredder carries the {c.environment} environment&apos;s mail, so{" "}
          <strong>every message is shredded</strong> and none reaches anyone, whatever the
          allow-list holds.
        </p>
        <div className="grid gap-6 sm:grid-cols-2">
          <Column tone="success" label="Delivered">
            <Kind title="Nothing" />
          </Column>
          <Column tone="destructive" label="Shredded">
            <Kind title="Every message, to anyone" />
          </Column>
        </div>
        {listed && (
          <p className="text-muted-foreground text-xs">
            Once Mailgun carries the mail again, only the allowed recipients and the
            always-delivered tags get past the list.
          </p>
        )}
      </div>
    );

  if (!listed)
    return (
      <div className="space-y-3">
        <p className="text-sm">
          The allow-list is empty, so <strong>every message is delivered</strong> to everyone it is
          addressed to. Nothing is shredded.
        </p>
        <div className="grid gap-6 sm:grid-cols-2">
          <Column tone="success" label="Delivered">
            <Kind title="Every message, to everyone it is addressed to" />
          </Column>
          <Column tone="destructive" label="Shredded">
            <Kind title="Nothing" />
          </Column>
        </div>
      </div>
    );

  return (
    <div className="space-y-3">
      <p className="text-sm">
        Mailgun carries the {c.environment} environment&apos;s mail, and{" "}
        <strong>only the mail below is delivered</strong>. Every other message is shredded: it is
        accepted, recorded as shredded and kept as a file, and never reaches anyone.
      </p>
      <div className="grid gap-6 sm:grid-cols-2">
        <Column tone="success" label="Delivered">
          <Kind title="A message to one of these addresses or domains">
            <Entries values={c.allowedRecipients} />
          </Kind>
          <Kind title="A dispatch of one message, to anyone, from a client with one of these tags">
            <Rules rules={c.alwaysDeliver} />
          </Kind>
        </Column>
        <Column tone="destructive" label="Shredded">
          <Kind title="A message to anyone else" />
          <Kind title="A dispatch of more than one message, even with an always-delivered tag, to anyone not listed" />
          <Kind title="Any cc or bcc not listed, taken off a message that is delivered" />
        </Column>
      </div>
      <p className="text-muted-foreground text-xs">
        Each delivery records why it was delivered or shredded. The allowed recipients are changed
        in configuration. A client&apos;s always-delivered tags are changed on its page, by its
        managers or an operator.
      </p>
    </div>
  );
}
