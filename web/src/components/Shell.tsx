import { useState } from "react";
import { Link, NavLink, Outlet } from "react-router";
import { useQuery, useQueryClient } from "@tanstack/react-query";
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
import { PageContainer } from "@/components/ui/page-container";
import { PageError, PageLoading } from "@/components/PageState";
import { NotFoundPage } from "@/routes/NotFoundPage";
import { useSession } from "@/hooks/useSession";
import { api, signInUrl } from "@/lib/api";
import type { Session, SignInCompany } from "@/lib/types";

// Shredded mail and the couriers are the deployment's own, so only an operator is shown them.
// A manager is shown their client's mail and the client itself.
const allPages = [
  {
    to: "/",
    label: "Dispatches",
    icon: "fa-sharp fa-regular fa-paper-plane",
    end: true,
    operatorOnly: false,
  },
  {
    to: "/shredded",
    label: "Shredded mail",
    icon: "fa-sharp fa-regular fa-scissors",
    end: false,
    operatorOnly: true,
  },
  {
    to: "/clients",
    label: "Clients",
    icon: "fa-sharp fa-regular fa-key",
    end: false,
    operatorOnly: false,
  },
  {
    to: "/couriers",
    label: "Couriers",
    icon: "fa-sharp fa-regular fa-truck-fast",
    end: false,
    operatorOnly: true,
  },
];

/** A page only an operator has. Anyone else is told it is not there, as the API would. */
export function OperatorOnly({ children }: { children: React.ReactNode }) {
  const session = useSession();
  return session.data?.isOperator ? children : <NotFoundPage />;
}

function Navigation({ isOperator }: { isOperator: boolean }) {
  const pages = allPages.filter((page) => isOperator || !page.operatorOnly);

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

function ThemeToggle() {
  const [dark, setDark] = useState(() => document.documentElement.classList.contains("dark"));

  function toggle() {
    const next = !dark;
    document.documentElement.classList.toggle("dark", next);
    try {
      localStorage.setItem("clip.theme", next ? "dark" : "light");
    } catch {
      /* the choice lasts for this visit only */
    }
    setDark(next);
  }

  return (
    <Button
      variant="ghost"
      size="icon"
      onClick={toggle}
      aria-label={dark ? "Use the light theme" : "Use the dark theme"}
    >
      <i className={`fa-sharp fa-regular ${dark ? "fa-sun" : "fa-moon"}`} aria-hidden="true" />
    </Button>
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

/**
 * The way in. The API offers only the companies whose people come back to this host, so each
 * host names its own company. One button for each company offered, because a person's address
 * is only believed from their own company's identity provider; a plain button when none is
 * known yet.
 */
export function SignIn() {
  const companies = useQuery({
    queryKey: ["companies"],
    queryFn: () => api<SignInCompany[]>("/auth/companies"),
    staleTime: Infinity,
  });

  const offered = companies.data ?? [];

  if (offered.length === 0)
    return (
      <Button asChild className="w-full">
        <a href={signInUrl()}>Sign in</a>
      </Button>
    );

  if (offered.length === 1)
    return (
      <Button asChild className="w-full">
        <a href={signInUrl(offered[0].handle)}>Sign in with {offered[0].name}</a>
      </Button>
    );

  return (
    <div className="space-y-2">
      {offered.map((company) => (
        <Button key={company.handle} asChild variant="outline" className="w-full">
          <a href={signInUrl(company.handle)}>Sign in with {company.name}</a>
        </Button>
      ))}
    </div>
  );
}

/** The whole page for someone who cannot see the app: signed out, or signed in without access. */
function Gate({ session }: { session: Session | null }) {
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
            <SignIn />
          </>
        ) : (
          <>
            <p className="text-sm">
              You are signed in as <span className="font-medium">{session.email}</span>, and that
              address does not have access to Clip.
            </p>
            <p className="text-muted-foreground text-sm">
              Ask an administrator to add it, or sign out and sign in with your other company.
            </p>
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
        <PageError error={session.error} />
      </PageContainer>
    );

  if (!session.data || session.data.role === "none") return <Gate session={session.data} />;

  const { email, environment, isOperator } = session.data;

  return (
    <AppShell>
      <SkipLink />
      <Sidebar className="hidden md:flex">
        <Navigation isOperator={isOperator} />
      </Sidebar>
      <SidebarSheet>
        <Sidebar>
          <Navigation isOperator={isOperator} />
        </Sidebar>
      </SidebarSheet>
      <ShellBody>
        <Topbar>
          <SidebarTrigger />
          {/* Anything but live is named, so nobody mistakes a test environment for the real one. */}
          {environment.toLowerCase() !== "live" && <Badge variant="warning">{environment}</Badge>}
          <span className="flex-1" />
          <span className="text-muted-foreground hidden text-sm sm:inline">{email}</span>
          <ThemeToggle />
          <Button variant="ghost" size="sm" onClick={signOut}>
            Sign out
          </Button>
          <HelpMenu isOperator={isOperator} />
        </Topbar>
        <ShellMain>
          <Outlet />
        </ShellMain>
      </ShellBody>
    </AppShell>
  );
}
