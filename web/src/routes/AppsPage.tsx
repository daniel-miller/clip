import { Link } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { Badge } from "@/components/ui/badge";
import { PageHeader } from "@/components/ui/page-header";
import { PageError, PageLoading } from "@/components/PageState";
import {
  GridBody,
  GridHeader,
  GridRow,
  GridScroller,
  SearchCard,
  SearchContainer,
  SearchEmpty,
  type GridColumn,
} from "@/components/SearchPage";
import { api } from "@/lib/api";
import { formatAbsolute } from "@/lib/dates";
import { count } from "@/lib/status";
import type { App } from "@/lib/types";

const COLUMNS: GridColumn[] = [
  { key: "app", label: "App" },
  { key: "domains", label: "Sending domains", width: "28%" },
  { key: "keys", label: "Active keys", align: "end", width: "130px" },
  { key: "lastUsed", label: "Key last used", width: "170px" },
  { key: "mailouts", label: "Mailouts", align: "end", width: "130px" },
];

// No toolbar and no pager: a deployment has a handful of apps, all of which fit on one screen.
export function AppsPage() {
  const apps = useQuery({
    queryKey: ["apps"],
    queryFn: () => api<App[]>("/operator/apps"),
  });

  const total = apps.data?.length ?? 0;

  return (
    <SearchContainer>
      <PageHeader
        title="Apps"
        subtitle={
          <span className="block min-h-[18px]">
            {apps.data &&
              `${total.toLocaleString()} ${total === 1 ? "app sends" : "apps send"} through Clip`}
          </span>
        }
        restricted={[
          "An operator sees every app, and opens each to edit it and to issue and revoke its keys.",
        ]}
      />

      <SearchCard>
        {apps.isPending ? (
          <div className="p-4">
            <PageLoading rows={3} />
          </div>
        ) : apps.isError ? (
          <div className="p-4">
            <PageError error={apps.error} onRetry={() => void apps.refetch()} />
          </div>
        ) : total === 0 ? (
          <SearchEmpty message="No app has been added yet" />
        ) : (
          <GridScroller minWidth={900}>
            <GridHeader columns={COLUMNS} />
            <GridBody>
              {apps.data.map((app) => (
                <GridRow key={app.handle}>
                  <div className="min-w-0">
                    <div className="flex min-w-0 items-center gap-2">
                      <Link
                        to={`/apps/${encodeURIComponent(app.handle)}`}
                        className="text-link truncate font-medium hover:underline"
                      >
                        {app.name}
                      </Link>
                      {!app.isEnabled && (
                        <Badge variant="destructive" className="shrink-0">
                          Disabled
                        </Badge>
                      )}
                    </div>
                    <div className="text-muted-foreground truncate font-mono text-xs">
                      {app.handle}
                    </div>
                  </div>
                  <div className="min-w-0 font-mono text-xs">
                    {app.domains.length === 0
                      ? "None"
                      : app.domains.map((domain) => (
                          <div key={domain} className="truncate">
                            {domain}
                          </div>
                        ))}
                  </div>
                  <div className="text-right font-mono">{app.activeKeys}</div>
                  <span className="font-mono text-xs whitespace-nowrap">
                    {app.lastUsedAt ? formatAbsolute(app.lastUsedAt) : "Never"}
                  </span>
                  <div className="text-right font-mono">
                    <Link
                      to={`/mailouts?app=${encodeURIComponent(app.handle)}`}
                      className="text-link hover:underline"
                    >
                      {count(app.mailouts)}
                    </Link>
                  </div>
                </GridRow>
              ))}
            </GridBody>
          </GridScroller>
        )}
      </SearchCard>

      <p className="text-muted-foreground text-sm">
        Keys are issued and revoked on each app&apos;s page, where its name, handle and sending
        domains are edited too. A new app is added from the command line on the server.
      </p>
    </SearchContainer>
  );
}
