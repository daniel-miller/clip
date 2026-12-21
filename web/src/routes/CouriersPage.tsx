import { useQuery } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import { GroupCard } from "@/components/GroupCard";
import { PageFailed, PageSkeleton } from "@/components/PageState";
import { api } from "@/lib/api";
import type { Couriers } from "@/lib/types";

function OnOff({ on, yes, no }: { on: boolean; yes: string; no: string }) {
  return <Badge variant={on ? "success" : "warning"}>{on ? yes : no}</Badge>;
}

/** Machine values one to a line, or a quiet word when there are none. */
function Listed({ values, none }: { values: string[]; none: string }) {
  if (values.length === 0) return <span className="text-muted-foreground font-normal">{none}</span>;

  return values.map((value) => (
    <span key={value} className="block font-mono">
      {value}
    </span>
  ));
}

/**
 * Each client's tag that goes past the allow-list, one to a line, or a quiet word when none. A
 * tag added on a client's page says so, since configuration does not hold it.
 */
function Rules({ rules }: { rules: Couriers["alwaysDeliver"] }) {
  if (rules.length === 0) return <span className="text-muted-foreground font-normal">none</span>;

  return rules.map((rule) => (
    <span key={`${rule.client} ${rule.tag}`} className="block">
      <span className="font-mono">{rule.client}</span> tagged{" "}
      <span className="font-mono">{rule.tag}</span>
      {!rule.isConfigured && (
        <span className="text-muted-foreground block text-xs font-normal">
          Added on the client&apos;s page
        </span>
      )}
    </span>
  ));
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

  const c = couriers.data;
  const sends = c.active === "mailgun";
  const chosen = c.active !== c.configured;
  const limited = c.allowedRecipients.length > 0;

  return (
    <PageContainer>
      <PageHeader
        title="Couriers"
        subtitle={`How the ${c.environment} environment sends mail. The courier can be switched on the Settings page to one that reaches fewer people. Anything else means editing its configuration and restarting.`}
      />

      <div className="grid items-start gap-4 lg:grid-cols-2">
        <GroupCard
          title="Active courier"
          fields={[
            {
              label: "Courier",
              value: <Badge variant={sends ? "default" : "secondary"}>{c.active}</Badge>,
            },
            // Only while an operator's choice stands in for configuration's.
            ...(chosen
              ? [
                  {
                    label: "Configuration names",
                    value: <span className="font-mono">{c.configured}</span>,
                  },
                ]
              : []),
            {
              label: "Worker",
              value: <OnOff on={c.workerEnabled} yes="Running" no="Switched off" />,
            },
            {
              label: "Bodies kept for",
              value: c.retainDays > 0 ? `${c.retainDays} days after a dispatch finishes` : "Ever",
            },
          ]}
          note={
            (chosen ? "Chosen on the Settings page in place of configuration's courier. " : "") +
            (sends
              ? "Mail is handed to Mailgun."
              : "Every message is accepted and none is sent. Each is kept as a file to look at.")
          }
        />

        <GroupCard
          title="Mailgun"
          fields={[
            {
              label: "Sending domains",
              value: <Listed values={c.mailgunDomains} none="none" />,
            },
            {
              label: "Delivery events",
              value: <OnOff on={c.receivesEvents} yes="Accepted" no="Refused, no signing key" />,
            },
          ]}
          note="A domain is listed when this environment holds a key for it."
        />

        <GroupCard
          title="Allowed recipients"
          fields={[
            {
              label: "Mail reaches",
              value: <Listed values={c.allowedRecipients} none="everyone" />,
            },
            // A rule only matters while there is a list for it to get past.
            ...(limited
              ? [{ label: "Always delivered", value: <Rules rules={c.alwaysDeliver} /> }]
              : []),
          ]}
          note={
            limited
              ? "Mail really reaches only these addresses and domains, and mail to anyone else is shredded. The exception is a dispatch of one message whose client and tag are always delivered. Each client's page changes its tags."
              : "No list is set, so mail reaches everyone it is addressed to."
          }
        />
      </div>
    </PageContainer>
  );
}
