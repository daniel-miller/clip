import { Link } from "react-router";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { cn } from "@/lib/cn";

export const repositoryUrl = "https://github.com/daniel-miller/clip";
export const licenceUrl = `${repositoryUrl}/blob/main/LICENSE`;

function ExternalItem({ href, icon, label }: { href: string; icon: string; label: string }) {
  return (
    <DropdownMenuItem asChild>
      <a href={href} target="_blank" rel="noreferrer">
        <i className={cn(icon, "fa-fw shrink-0")} aria-hidden="true" />
        <span className="flex-1">{label}</span>
      </a>
    </DropdownMenuItem>
  );
}

/**
 * The Help menu at the right end of the top bar. The System page describes the deployment, so
 * only an operator is offered it.
 */
export function HelpMenu({ isOperator }: { isOperator: boolean }) {
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" className="h-8 gap-1.5 px-2" aria-label="Help">
          <i className="fa-sharp fa-regular fa-circle-question fa-fw" aria-hidden="true" />
          <span className="hidden sm:inline">Help</span>
          <i
            className="fa-sharp fa-regular fa-chevron-down text-xs opacity-60"
            aria-hidden="true"
          />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-56">
        <DropdownMenuLabel>Resources</DropdownMenuLabel>
        <ExternalItem href={repositoryUrl} icon="fa-brands fa-github" label="Project" />
        <ExternalItem href={licenceUrl} icon="fa-sharp fa-regular fa-scroll" label="Legal" />
        {isOperator && (
          <DropdownMenuItem asChild>
            <Link to="/about">
              <i className="fa-sharp fa-regular fa-server fa-fw shrink-0" aria-hidden="true" />
              <span className="flex-1">System</span>
            </Link>
          </DropdownMenuItem>
        )}
        {isOperator && (
          <DropdownMenuItem asChild>
            <Link to="/settings">
              <i className="fa-sharp fa-regular fa-sliders fa-fw shrink-0" aria-hidden="true" />
              <span className="flex-1">Settings</span>
            </Link>
          </DropdownMenuItem>
        )}
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
