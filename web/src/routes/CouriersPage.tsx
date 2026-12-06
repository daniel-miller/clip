import { useQuery } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import { Fact, PageError, PageLoading } from "@/components/PageState";
import { api } from "@/lib/api";
import type { Couriers } from "@/lib/types";

function OnOff({ on, yes, no }: { on: boolean; yes: string; no: string }) {
  return <Badge variant={on ? "success" : "warning"}>{on ? yes : no}</Badge>;
}

export function CouriersPage() {
  const couriers = useQuery({
    queryKey: ["couriers"],
    queryFn: () => api<Couriers>("/operator/couriers"),
  });

  if (couriers.isPending)
    return (
      <PageContainer>
        <PageLoading rows={4} />
      </PageContainer>
    );

  if (couriers.isError)
    return (
      <PageContainer>
        <PageError error={couriers.error} />
      </PageContainer>
    );

  const c = couriers.data;
  const sends = c.active === "mailgun";

  return (
    <PageContainer>
      <PageHeader
        title="Couriers"
        subtitle={`How the ${c.environment} environment sends mail. Changing any of this means editing its configuration and restarting.`}
      />

      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2">
            Active courier
            <Badge variant={sends ? "default" : "secondary"}>{c.active}</Badge>
          </CardTitle>
          <CardDescription>
            {sends
              ? "Mail is handed to Mailgun."
              : "Every message is accepted and none is sent. Each is kept as a file to look at."}
          </CardDescription>
        </CardHeader>
        <CardContent>
          <dl className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <Fact label="Worker">
              <OnOff on={c.workerEnabled} yes="Running" no="Switched off" />
            </Fact>
            <Fact label="Bodies kept for">
              {c.retainDays > 0 ? `${c.retainDays} days after a dispatch finishes` : "Ever"}
            </Fact>
          </dl>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Mailgun</CardTitle>
          <CardDescription>The sending domains this environment holds a key for</CardDescription>
        </CardHeader>
        <CardContent>
          <dl className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <Fact label="Domains">
              {c.mailgunDomains.length === 0 ? (
                "None"
              ) : (
                <span className="font-mono text-xs">
                  {c.mailgunDomains.map((domain) => (
                    <span key={domain} className="block">
                      {domain}
                    </span>
                  ))}
                </span>
              )}
            </Fact>
            <Fact label="Delivery events">
              <OnOff on={c.receivesEvents} yes="Accepted" no="Refused, no signing key" />
            </Fact>
          </dl>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Allowed recipients</CardTitle>
          <CardDescription>
            {c.allowedRecipients.length === 0
              ? "No list is set, so mail reaches everyone it is addressed to."
              : "Mail really reaches only these addresses and domains. Mail to anyone else is shredded."}
          </CardDescription>
        </CardHeader>
        {c.allowedRecipients.length > 0 && (
          <CardContent>
            <ul className="font-mono text-xs">
              {c.allowedRecipients.map((entry) => (
                <li key={entry}>{entry}</li>
              ))}
            </ul>
          </CardContent>
        )}
      </Card>
    </PageContainer>
  );
}
