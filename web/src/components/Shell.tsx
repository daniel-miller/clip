import { Link, NavLink, Outlet } from "react-router";
import { useQueryClient } from "@tanstack/react-query";
import {
  AppShell,
  ShellBody,
  ShellMain,
  Sidebar,
  SidebarBrand,
  SidebarFooter,
  SidebarNav,
  SidebarNavItem,
  SidebarSheet,
  SidebarTrigger,
  SkipLink,
  Topbar,
} from "@/components/ui/app-shell";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { HelpMenu } from "@/components/HelpMenu";
import { UserMenu } from "@/components/UserMenu";
import { PageContainer } from "@/components/ui/page-container";
import { PageFailed, PageLoading } from "@/components/PageState";
import { useSession } from "@/hooks/useSession";
import { api, signInUrl } from "@/lib/api";
import type { Session } from "@/lib/types";

// The dashboard matches its own address only, or it would be lit on every page. The dispatch list
// stays lit on a dispatch's own page, which sits under it.
const pages = [
  {
    to: "/",
    label: "Dashboard",
    icon: "fa-sharp fa-regular fa-gauge",
    end: true,
  },
  {
    to: "/dispatches",
    label: "Dispatches",
    icon: "fa-sharp fa-regular fa-paper-plane",
    end: false,
  },
  {
    to: "/events",
    label: "Events",
    icon: "fa-sharp fa-regular fa-list-timeline",
    end: false,
  },
  {
    to: "/shredded",
    label: "Shredded mail",
    icon: "fa-sharp fa-regular fa-scissors",
    end: false,
  },
  {
    to: "/clients",
    label: "Clients",
    icon: "fa-sharp fa-regular fa-key",
    end: false,
  },
  {
    to: "/couriers",
    label: "Couriers",
    icon: "fa-sharp fa-regular fa-truck-fast",
    end: false,
  },
];

function Navigation() {
  return (
    <>
      <SidebarBrand>
        <Link to="/">Clip</Link>
      </SidebarBrand>
      <SidebarNav aria-label="Pages">
        {pages.map((page) => (
          <SidebarNavItem key={page.to} asChild icon={page.icon}>
            <NavLink to={page.to} end={page.end}>
              {page.label}
            </NavLink>
          </SidebarNavItem>
        ))}
      </SidebarNav>
      <SidebarFooter>
        <span className="text-muted-foreground font-mono text-xs">v{__APP_VERSION__}</span>
      </SidebarFooter>
    </>
  );
}

function useSignOut() {
  const queryClient = useQueryClient();

  return async () => {
    await api<void>("/auth/sign-out", { method: "POST" });
    queryClient.clear();
    window.location.assign("/");
  };
}

/** The whole page for someone who cannot see the app: signed out, or signed in without access. */
export function Gate({ session }: { session: Session | null }) {
  const signOut = useSignOut();

  return (
    <main className="flex h-full items-center justify-center p-6">
      <div className="border-border bg-card w-full max-w-sm space-y-4 rounded-lg border p-6 text-center">
        <i className="fa-sharp fa-regular fa-paperclip text-primary text-3xl" aria-hidden="true" />
        <h1 className="text-xl font-semibold">Clip</h1>
        {session === null ? (
          <>
            <p className="text-muted-foreground text-sm">
              Sign in to see what Clip is holding and what it has sent.
            </p>
            <Button asChild className="w-full">
              <a href={signInUrl}>Sign in</a>
            </Button>
          </>
        ) : (
          <>
            <p className="text-sm">
              You are signed in as <span className="font-medium">{session.email}</span>, and that
              address does not have access to Clip.
            </p>
            <p className="text-muted-foreground text-sm">Ask an operator to add it to the list.</p>
            <Button variant="outline" className="w-full" onClick={signOut}>
              Sign out
            </Button>
          </>
        )}
      </div>
    </main>
  );
}

export function Shell() {
  const session = useSession();
  const signOut = useSignOut();

  if (session.isPending)
    return (
      <PageContainer>
        <PageLoading rows={3} />
      </PageContainer>
    );

  if (session.isError)
    return (
      <PageContainer>
        <PageFailed
          title="Couldn't check your sign-in"
          error={session.error}
          onRetry={() => void session.refetch()}
        />
      </PageContainer>
    );

  if (!session.data?.isOperator) return <Gate session={session.data ?? null} />;

  const { environment } = session.data;

  return (
    <AppShell>
      <SkipLink />
      <Sidebar className="hidden md:flex">
        <Navigation />
      </Sidebar>
      <SidebarSheet>
        <Sidebar>
          <Navigation />
        </Sidebar>
      </SidebarSheet>
      <ShellBody>
        <Topbar>
          <SidebarTrigger />
          {/* Anything but live is named, so nobody mistakes a test environment for the real one. */}
          {environment.toLowerCase() !== "live" && <Badge variant="warning">{environment}</Badge>}
          <div className="ml-auto flex items-center gap-1">
            <UserMenu session={session.data} onSignOut={signOut} />
            <HelpMenu />
          </div>
        </Topbar>
        <ShellMain>
          <Outlet />
        </ShellMain>
      </ShellBody>
    </AppShell>
  );
}
