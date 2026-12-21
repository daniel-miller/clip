import { useQuery } from "@tanstack/react-query";
import { ActiveCourierChoice } from "@/components/ActiveCourierChoice";
import { AllowListPanel } from "@/components/AllowListPanel";
import { PageFailed, PageSkeleton } from "@/components/PageState";
import { Card } from "@/components/ui/card";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import { api } from "@/lib/api";
import type { Setting, Settings } from "@/lib/types";

/** The one setting this page changes. Configuration keys are matched without regard to case. */
const ACTIVE_COURIER = "clip:couriers:active";

/**
 * Settings are grouped by their first two sections, so `Clip:Worker:BatchSize` sits under
 * `Clip:Worker` as `BatchSize`. A setting with two sections or fewer keeps only the first as its
 * group, so `Release:Environment` sits under `Release`.
 */
function grouped(
  settings: Setting[],
): { group: string; rows: { name: string; setting: Setting }[] }[] {
  const groups = new Map<string, { name: string; setting: Setting }[]>();

  for (const setting of settings) {
    const parts = setting.key.split(":");
    const depth = Math.max(1, Math.min(2, parts.length - 1));
    const group = parts.slice(0, depth).join(":");
    const name = parts.slice(depth).join(":");

    const rows = groups.get(group) ?? [];
    rows.push({ name, setting });
    groups.set(group, rows);
  }

  return [...groups].map(([group, rows]) => ({ group, rows }));
}

function Quiet({ children }: { children: React.ReactNode }) {
  return <span className="text-muted-foreground font-sans font-normal">{children}</span>;
}

function Value({ setting }: { setting: Setting }) {
  if (setting.isSecret) return <Quiet>{setting.isSet ? "Set, not shown" : "Not set"}</Quiet>;
  if (!setting.isSet) return <Quiet>Empty</Quiet>;
  return <>{setting.value}</>;
}

/**
 * Every configuration value the API read for this environment, after a plain statement of which
 * mail it delivers and which it shreds. One value can be changed here: the active courier, for
 * one that reaches fewer people than configuration's. Every other setting is changed where the
 * deployment keeps it, and most take a restart to come into force.
 */
export function SettingsPage() {
  const settings = useQuery({
    queryKey: ["settings"],
    queryFn: () => api<Settings>("/diagnostic/settings"),
  });

  if (settings.isPending)
    return (
      <PageContainer>
        <PageSkeleton />
      </PageContainer>
    );

  if (settings.isError)
    return (
      <PageContainer>
        <PageFailed
          title="Couldn't load the settings"
          error={settings.error}
          onRetry={() => void settings.refetch()}
        />
      </PageContainer>
    );

  const total = settings.data.settings.length;

  return (
    <PageContainer>
      <PageHeader
        title="Settings"
        subtitle={`${total.toLocaleString()} configuration values read by the ${settings.data.environment} environment`}
        restrictedLabel="Operators only"
        restricted={[
          "Only an operator sees the settings.",
          "A secret is never sent to the browser. A key, a secret, a password or a token shows only whether it is set, and a password inside a connection string is struck out.",
        ]}
      />

      <AllowListPanel />

      <div className="grid items-start gap-4 lg:grid-cols-2">
        {grouped(settings.data.settings).map(({ group, rows }) => (
          <Card key={group} className="overflow-hidden">
            <div className="border-border bg-muted/30 border-b px-4 py-2.5">
              <h2 className="font-mono text-sm font-semibold">{group}</h2>
            </div>
            <dl className="px-4 pt-1 pb-3">
              {rows.map(({ name, setting }) => (
                <div
                  key={setting.key}
                  className="border-border/50 flex min-h-11 items-baseline justify-between gap-4 border-b py-2.5 last:border-0"
                >
                  <dt
                    className="text-muted-foreground shrink-0 font-mono text-sm"
                    title={setting.key}
                  >
                    {name}
                  </dt>
                  <dd className="min-w-0 text-right font-mono text-sm font-medium break-all">
                    {setting.key.toLowerCase() === ACTIVE_COURIER ? (
                      <ActiveCourierChoice environment={settings.data.environment} />
                    ) : (
                      <Value setting={setting} />
                    )}
                  </dd>
                </div>
              ))}
            </dl>
          </Card>
        ))}
      </div>

      <p className="text-muted-foreground text-sm">
        These are the values as configuration holds them. Most are read once when the API starts, so
        a change made since comes into force at the next restart. The active courier is the
        exception: one chosen here carries the mail from the worker&apos;s next pass, and stays in
        force through a restart until it is changed back here.
      </p>
    </PageContainer>
  );
}
