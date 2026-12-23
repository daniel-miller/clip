import { useQuery } from "@tanstack/react-query";
import { Link } from "react-router";
import { Badge } from "@/components/ui/badge";
import { Card } from "@/components/ui/card";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import { CardHeading, GroupCard, type GroupField } from "@/components/GroupCard";
import { MailReachStrip } from "@/components/MailReachStrip";
import { PageFailed, PageSkeleton } from "@/components/PageState";
import { api } from "@/lib/api";
import { cn } from "@/lib/cn";
import { plural, who } from "@/lib/status";
import type { AlwaysDeliverTag, Couriers } from "@/lib/types";

const COURIER_NAMES: Record<string, string> = { mailgun: "Mailgun", shredder: "Shredder" };

function OnOff({ on, yes, no }: { on: boolean; yes: string; no: string }) {
  return <Badge variant={on ? "success" : "warning"}>{on ? yes : no}</Badge>;
}

/** Colored as the marker in the page's top bar is, except that live is named here too. */
function EnvironmentBadge({ name }: { name: string }) {
  const live = name.toLowerCase() === "live";
  return (
    <Badge
      variant="warning"
      className={cn("tracking-normal capitalize", live && "bg-env-live text-card")}
    >
      {name}
    </Badge>
  );
}

/** A quiet explanation under a value, beside what it explains. */
function Sub({ children }: { children: React.ReactNode }) {
  return <span className="text-muted-foreground mt-0.5 block text-xs font-normal">{children}</span>;
}

function CourierCard({ couriers: c }: { couriers: Couriers }) {
  const mailgun = c.active === "mailgun";

  const fields: GroupField[] = [
    { label: "Worker", value: <OnOff on={c.workerEnabled} yes="Running" no="Switched off" /> },
    // Only the active courier's own settings.
    ...(mailgun
      ? [
          {
            label: "Sending domains",
            stacked: c.mailgunDomains.length > 1,
            value: (
              <>
                {c.mailgunDomains.length === 0 ? (
                  <span className="text-muted-foreground font-normal">None</span>
                ) : (
                  c.mailgunDomains.map((domain) => (
                    <span key={domain} className="block font-mono [overflow-wrap:anywhere]">
                      {domain}
                    </span>
                  ))
                )}
                <Sub>Listed when this environment holds a key for it</Sub>
              </>
            ),
          },
          {
            label: "Delivery events",
            value: (
              <>
                <OnOff on={c.receivesEvents} yes="Receiving" no="Refused, no signing key" />
                {c.receivesEvents && (
                  <Link
                    to="/events"
                    className="text-link mt-0.5 block text-xs font-normal hover:underline"
                  >
                    See delivery events
                  </Link>
                )}
              </>
            ),
          },
        ]
      : []),
    {
      label: "Message bodies kept for",
      value:
        c.retainDays > 0 ? (
          <>
            {plural(c.retainDays, "day", "days")}
            <Sub>After a mailout finishes</Sub>
          </>
        ) : (
          "Ever"
        ),
    },
  ];

  return (
    <GroupCard
      title={`Courier: ${COURIER_NAMES[c.active] ?? c.active}`}
      hover={c.active}
      action={
        <Link to="/settings" className="text-link text-sm-minus hover:underline">
          Change on Settings
        </Link>
      }
      description={
        <>
          <p className="text-muted-foreground text-sm">
            {mailgun
              ? "Mail is handed to Mailgun, which delivers it."
              : "Every message is accepted and none is sent. Each is kept as a file to look at."}
          </p>
          {c.active !== c.configured && (
            <p className="text-warning-strong text-sm-minus flex items-baseline gap-1.5">
              <i className="fa-sharp fa-regular fa-circle-info text-xs" aria-hidden="true" />
              <span>
                Chosen on the Settings page in place of configuration&apos;s{" "}
                <span className="font-mono">{c.configured}</span>.
              </span>
            </p>
          )}
        </>
      }
      fields={fields}
    />
  );
}

function RulesTable({ rules }: { rules: AlwaysDeliverTag[] }) {
  if (rules.length === 0)
    return <p className="text-muted-foreground mt-1 text-sm">No tags are always delivered.</p>;

  return (
    <Table className="table-fixed" aria-labelledby="always-delivered">
      <TableHeader>
        <TableRow>
          <TableHead scope="col" className="text-sm-minus w-[30%]">
            App
          </TableHead>
          <TableHead scope="col" className="text-sm-minus">
            Tag
          </TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {rules.map((rule) => (
          <TableRow key={`${rule.client} ${rule.tag}`}>
            <TableCell className="align-top [overflow-wrap:anywhere]">
              <Link
                to={`/apps/${encodeURIComponent(rule.client)}`}
                className="text-link font-mono hover:underline"
              >
                {rule.client}
              </Link>
            </TableCell>
            <TableCell className="pr-0">
              <span className="font-mono [overflow-wrap:anywhere]">{rule.tag}</span>
              {!rule.isConfigured && (
                <Sub>
                  Added on the app&apos;s page
                  {rule.changedBy && ` by ${who(rule.changedBy)}`}
                </Sub>
              )}
            </TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}

function AllowedCard({ couriers: c }: { couriers: Couriers }) {
  const shredding = c.active === "shredder";
  const limited = c.allowedRecipients.length > 0;

  return (
    <Card className="p-4">
      <CardHeading title="Allowed recipients" />
      {shredding && (
        <p className="bg-muted text-muted-foreground text-sm-minus rounded-badge mt-2 px-2.5 py-1.5">
          Not in force while Shredder is the courier: nothing is delivered to anyone.
        </p>
      )}
      {limited ? (
        <>
          <p className="text-muted-foreground mt-2 text-sm">
            Mail is delivered only to these addresses and domains. Mail to anyone else is shredded,
            except a mailout of one message whose app and tag are listed below.
          </p>
          <h3
            id="delivered-to"
            className="text-muted-foreground text-sm-minus mt-3 mb-1.5 font-medium"
          >
            Delivered to
          </h3>
          <ul aria-labelledby="delivered-to" className="flex flex-wrap gap-1.5">
            {c.allowedRecipients.map((entry) => (
              <li
                key={entry}
                className="border-border bg-muted/50 rounded-badge text-sm-minus border px-2 py-0.5 font-mono [overflow-wrap:anywhere]"
              >
                {entry}
              </li>
            ))}
          </ul>
          <h3
            id="always-delivered"
            className="text-muted-foreground text-sm-minus mt-4 mb-1 font-medium"
          >
            Always delivered
          </h3>
          <RulesTable rules={c.alwaysDeliver} />
          <p className="text-muted-foreground mt-2.5 text-xs">
            Change an app&apos;s tags on its page.
          </p>
        </>
      ) : (
        <p className="text-muted-foreground mt-2 text-sm">
          {shredding
            ? "No list is set."
            : "No list is set, so mail reaches everyone it is addressed to."}
        </p>
      )}
    </Card>
  );
}

export function CouriersPage() {
  const couriers = useQuery({
    queryKey: ["couriers"],
    queryFn: () => api<Couriers>("/operator/couriers"),
  });

  if (couriers.isPending)
    return (
      <PageContainer>
        <PageSkeleton />
      </PageContainer>
    );

  if (couriers.isError)
    return (
      <PageContainer>
        <PageFailed
          title="Couldn't load the couriers"
          error={couriers.error}
          onRetry={() => void couriers.refetch()}
        />
      </PageContainer>
    );

  // Only rules in force: a default an operator took away no longer applies.
  const c = {
    ...couriers.data,
    alwaysDeliver: couriers.data.alwaysDeliver.filter((rule) => !rule.isRemoved),
  };

  return (
    <PageContainer className="space-y-5">
      <PageHeader
        title={
          <span className="flex items-center gap-2.5">
            Couriers
            <EnvironmentBadge name={c.environment} />
          </span>
        }
        subtitle="How this environment sends mail, and who it really reaches"
      />

      <MailReachStrip couriers={c} />

      <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,420px),1fr))] items-start gap-4">
        <CourierCard couriers={c} />
        <AllowedCard couriers={c} />
      </div>

      <p className="text-muted-foreground text-xs">
        The active courier can be changed on the Settings page, and an app&apos;s always-delivered
        tags on its page. Everything else here comes from configuration, and changing it means
        editing the configuration and restarting.
      </p>
    </PageContainer>
  );
}
