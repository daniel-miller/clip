import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { useTheme, type ThemeMode } from "@/hooks/useTheme";
import { api } from "@/lib/api";
import type { DevView, Session } from "@/lib/types";

const themes: { value: ThemeMode; label: string; icon: string }[] = [
  { value: "light", label: "Light", icon: "fa-sharp fa-regular fa-sun" },
  { value: "dark", label: "Dark", icon: "fa-sharp fa-regular fa-moon" },
  { value: "system", label: "System", icon: "fa-sharp fa-regular fa-desktop" },
];

const roles: Record<Session["role"], string> = {
  operator: "Operator",
  manager: "Manager",
  none: "No access",
};

/**
 * Who is signed in, with the per-person settings and the way out. Theme lives here rather than
 * in the top bar because it is a person's choice, not the page's.
 */
export function UserMenu({ session, onSignOut }: { session: Session; onSignOut: () => void }) {
  const { mode, setMode } = useTheme();
  const queryClient = useQueryClient();

  // Only a workstation's own sign-in carries no company, and only it can change what it is.
  const devView = useQuery({
    queryKey: ["dev-view"],
    queryFn: () => api<DevView>("/auth/dev-view"),
    enabled: session.company === "",
    retry: false,
  });

  const viewAs = useMutation({
    mutationFn: (managerOf: string[]) =>
      api<void>("/auth/dev-view", {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ managerOf }),
      }),
    // Everything on screen was read as someone else.
    onSuccess: () => queryClient.invalidateQueries(),
  });

  const managerOf = devView.data?.managerOf ?? [];

  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" className="h-8 gap-1.5 px-2" aria-label="Account">
          <i className="fa-sharp fa-regular fa-circle-user" aria-hidden="true" />
          <span className="hidden max-w-48 truncate sm:inline">{session.email}</span>
          <i
            className="fa-sharp fa-regular fa-chevron-down text-xs opacity-60"
            aria-hidden="true"
          />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-56">
        <DropdownMenuLabel className="font-normal">
          <div className="truncate font-medium">{session.email}</div>
          <div className="text-muted-foreground truncate text-xs">
            {roles[session.role]}
            {session.company && (
              <>
                {" at "}
                <span className="font-mono">{session.company}</span>
              </>
            )}
          </div>
        </DropdownMenuLabel>
        <DropdownMenuSeparator />
        <DropdownMenuLabel className="text-muted-foreground text-xs font-normal">
          Theme
        </DropdownMenuLabel>
        {themes.map((t) => (
          <DropdownMenuItem key={t.value} onSelect={() => setMode(t.value)} className="pr-2">
            <i className={`${t.icon} fa-fw`} aria-hidden="true" />
            <span className="flex-1">{t.label}</span>
            {mode === t.value && <Selected />}
          </DropdownMenuItem>
        ))}
        {devView.data && (
          <>
            <DropdownMenuSeparator />
            <DropdownMenuLabel className="text-muted-foreground text-xs font-normal">
              View as, on this workstation
            </DropdownMenuLabel>
            <DropdownMenuItem onSelect={() => viewAs.mutate([])} className="pr-2">
              <i className="fa-sharp fa-regular fa-user-gear fa-fw" aria-hidden="true" />
              <span className="flex-1">Operator</span>
              {managerOf.length === 0 && <Selected />}
            </DropdownMenuItem>
            {devView.data.clients.map((handle) => (
              <DropdownMenuItem
                key={handle}
                onSelect={() => viewAs.mutate([handle])}
                className="pr-2"
              >
                <i className="fa-sharp fa-regular fa-user fa-fw" aria-hidden="true" />
                <span className="min-w-0 flex-1 truncate">
                  Manager of <span className="font-mono">{handle}</span>
                </span>
                {managerOf.length === 1 && managerOf[0] === handle && <Selected />}
              </DropdownMenuItem>
            ))}
          </>
        )}
        <DropdownMenuSeparator />
        <DropdownMenuItem onSelect={onSignOut}>
          <i className="fa-sharp fa-regular fa-arrow-right-from-bracket fa-fw" aria-hidden="true" />
          <span className="flex-1">Sign out</span>
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}

function Selected() {
  return (
    <i className="fa-sharp fa-regular fa-check text-primary" aria-label="Selected" role="img" />
  );
}
