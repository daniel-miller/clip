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
import type { Session } from "@/lib/types";

const themes: { value: ThemeMode; label: string; icon: string }[] = [
  { value: "light", label: "Light", icon: "fa-sharp fa-regular fa-sun" },
  { value: "dark", label: "Dark", icon: "fa-sharp fa-regular fa-moon" },
  { value: "system", label: "System", icon: "fa-sharp fa-regular fa-desktop" },
];

/**
 * Who is signed in, with the per-person settings and the way out. Theme lives here rather than
 * in the top bar because it is a person's choice, not the page's.
 */
export function UserMenu({ session, onSignOut }: { session: Session; onSignOut: () => void }) {
  const { mode, setMode } = useTheme();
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
            {session.company ? (
              <>
                Signed in with <span className="font-mono">{session.company}</span>
              </>
            ) : (
              "Workstation sign-in"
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
