import { Link } from "react-router";

/**
 * The one-line back link at the top of a detail page, in place of a breadcrumb.
 *
 * It points at the parent list and names only the list ("Dispatches", "Clients"). The page's own
 * H1 says which record you are on, so the trail never repeats the title the way a two-part
 * breadcrumb would. Muted until hovered, no underline.
 */
export function BackLink({ to, children }: { to: string; children: React.ReactNode }) {
  return (
    <Link
      to={to}
      className="text-muted-foreground hover:text-foreground focus-visible:ring-primary inline-flex w-fit items-center gap-1.5 text-sm transition-colors focus-visible:ring-2 focus-visible:outline-none"
    >
      <i className="fa-sharp fa-regular fa-arrow-left text-xs" aria-hidden="true" />
      <span>{children}</span>
    </Link>
  );
}
