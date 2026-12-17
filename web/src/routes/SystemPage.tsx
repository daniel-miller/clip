import { useQuery } from "@tanstack/react-query";
import { GroupCard } from "@/components/GroupCard";
import { PageFailed, PageSkeleton } from "@/components/PageState";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import { api } from "@/lib/api";
import { formatAbsolute, formatRelative } from "@/lib/dates";
import type { About } from "@/lib/types";

function formatBytes(n: number): string {
  if (n < 1024) return `${n} B`;
  const units = ["KiB", "MiB", "GiB", "TiB"];
  let v = n / 1024;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return `${v.toFixed(1)} ${units[i]}`;
}

/** A machine value - a host, a framework string, an id - set in mono per the value-formatting rules. */
function mono(value: React.ReactNode) {
  return <span className="font-mono break-all">{value}</span>;
}

/**
 * The deployment as it is running: the build, the process, who may operate it, and the session
 * looking.
 */
export function SystemPage() {
  const about = useQuery({
    queryKey: ["about"],
    queryFn: () => api<About>("/diagnostic/about"),
  });

  if (about.isPending)
    return (
      <PageContainer>
        <PageSkeleton />
      </PageContainer>
    );

  if (about.isError)
    return (
      <PageContainer>
        <PageFailed
          title="Couldn't load the system details"
          error={about.error}
          onRetry={() => void about.refetch()}
        />
      </PageContainer>
    );

  const { build, server, companies, session } = about.data;

  return (
    <PageContainer>
      <PageHeader
        title="System"
        subtitle={`Clip v${build.version}`}
        restricted={[
          "Operator access only. Your address must be in the Operators list of your company under Clip:Operators:Companies.",
          <>
            Enforced server-side by <code className="font-mono">GET /diagnostic/about</code>.
          </>,
          "Anyone else is shown a page that is not found.",
        ]}
      />

      {/* Two explicit columns rather than one auto-flowing grid: the runtime card is thirteen rows
          and the others are a few each, and a grid would leave a gap beside the long one. */}
      <div className="grid items-start gap-4 lg:grid-cols-2">
        <GroupCard
          title="Server and runtime"
          fields={[
            { label: "Host", value: mono(server.machineName) },
            { label: "Environment", value: server.environment },
            { label: "Framework", value: mono(server.framework) },
            { label: "OS", value: mono(server.operatingSystem) },
            { label: "Architecture", value: mono(server.architecture) },
            { label: "CPU cores", value: server.processorCount },
            { label: "Working set", value: formatBytes(server.workingSetBytes) },
            { label: "GC heap", value: formatBytes(server.gcTotalMemoryBytes) },
            { label: "Process ID", value: mono(server.processId) },
            {
              label: "Started",
              value: formatAbsolute(server.processStartedAt),
              sub: formatRelative(server.processStartedAt),
            },
            { label: "Uptime", value: server.processUptime },
            { label: "Server time", value: formatAbsolute(server.serverTime) },
            { label: "Timezone", value: server.timezone },
          ]}
        />

        <div className="space-y-4">
          <GroupCard
            title="Build"
            fields={[
              { label: "Version", value: mono(build.version) },
              ...(build.commit
                ? [{ label: "Commit", value: mono(build.commit.slice(0, 12)), title: build.commit }]
                : []),
            ]}
          />

          <GroupCard
            title="Operators"
            fields={companies.map((c) => ({
              label: c.name,
              value:
                c.operators.length === 0 ? (
                  <span className="text-muted-foreground font-normal">None listed</span>
                ) : (
                  <ul>
                    {c.operators.map((email) => (
                      <li key={email}>{email}</li>
                    ))}
                  </ul>
                ),
              sub: c.handle,
            }))}
            note={
              companies.length === 0 ? (
                <>
                  No company is configured, so the only sign-in is this workstation&apos;s own, from{" "}
                  <code className="font-mono">Clip:Operators:DevOperator</code>.
                </>
              ) : undefined
            }
          />

          <GroupCard
            title="Your session"
            fields={[
              { label: "Email", value: session.email },
              {
                label: "Company",
                value: session.company ? mono(session.company) : "Workstation sign-in",
              },
              { label: "Role", value: session.role },
              { label: "Lifetime", value: `${session.lifetimeHours} hours` },
              ...(session.expiresAt
                ? [
                    {
                      label: "Expires",
                      value: formatAbsolute(session.expiresAt),
                      sub: formatRelative(session.expiresAt),
                    },
                  ]
                : []),
            ]}
          />
        </div>
      </div>
    </PageContainer>
  );
}
