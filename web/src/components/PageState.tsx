import { isRouteErrorResponse, useNavigate, useRouteError } from "react-router";
import { Button } from "@/components/ui/button";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";
import { Skeleton } from "@/components/ui/skeleton";
import { problemMessage } from "@/lib/api";

/** Rows of placeholder, for a table or a card whose content is on its way. */
export function PageLoading({ rows = 6 }: { rows?: number }) {
  return (
    <div className="space-y-2" aria-busy="true" aria-label="Loading">
      {Array.from({ length: rows }, (_, i) => (
        <Skeleton key={i} className="h-9 w-full" />
      ))}
    </div>
  );
}

/**
 * The shape of a whole page while its first request is out: a title and a subtitle over two
 * blocks of content. Rows alone read as a table, which a detail page is not.
 */
export function PageSkeleton() {
  return (
    <div className="space-y-6" aria-busy="true" aria-label="Loading">
      <div className="space-y-2">
        <Skeleton className="h-8 w-48" />
        <Skeleton className="h-4 w-72" />
      </div>
      <Skeleton className="h-40 w-full" />
      <Skeleton className="h-64 w-full" />
    </div>
  );
}

/**
 * Why a request failed, in the place its content would have been. With a retry, it offers to ask
 * again: most failures here are a moment's network trouble or a server that was restarting.
 */
export function PageError({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  return (
    <div
      role="alert"
      className="border-danger/30 bg-danger/10 text-danger flex items-center gap-3 rounded-lg border px-4 py-3 text-sm"
    >
      <i className="fa-sharp fa-regular fa-circle-exclamation shrink-0" aria-hidden="true" />
      <span className="min-w-0 flex-1">{problemMessage(error)}</span>
      {onRetry && (
        <Button size="sm" variant="outline" className="text-foreground" onClick={onRetry}>
          Try again
        </Button>
      )}
    </div>
  );
}

/**
 * A page whose own request failed. The heading says what could not be loaded, so the page is
 * never a bare red box under a title that promised something else.
 */
export function PageFailed({
  title,
  error,
  onRetry,
  back,
}: {
  title: string;
  error: unknown;
  onRetry?: () => void;
  back?: React.ReactNode;
}) {
  return (
    <>
      <div className="space-y-1.5">
        {back}
        <PageHeader title={title} />
      </div>
      <PageError error={error} onRetry={onRetry} />
    </>
  );
}

/**
 * A record the address names that the server does not have, or will not show this person. It is
 * not an error: nothing failed, and trying again would get the same answer.
 */
export function RecordNotFound({
  title,
  back,
  children,
}: {
  title: string;
  back?: React.ReactNode;
  children: React.ReactNode;
}) {
  return (
    <div className="space-y-1.5">
      {back}
      <PageHeader title={title} subtitle={children} />
    </div>
  );
}

/** A label over a value, for the facts in a side panel. */
export function Fact({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="min-w-0">
      <dt className="text-muted-foreground text-xs">{label}</dt>
      <dd className="mt-0.5 text-sm break-words">{children}</dd>
    </div>
  );
}

/**
 * What a route shows when its page throws while rendering, in place of the router's own screen.
 * It names what went wrong and offers a reload, which is the one thing that can help.
 */
export function RouteError() {
  const error = useRouteError();
  const navigate = useNavigate();

  const reason = isRouteErrorResponse(error)
    ? `${error.status} ${error.statusText}`
    : error instanceof Error
      ? error.message
      : "Something unexpected stopped it.";

  return (
    <PageContainer width="narrow">
      <PageHeader title="This page stopped working" subtitle={reason} />
      <div
        role="alert"
        className="border-border bg-card flex items-center gap-3 rounded-lg border px-4 py-3 text-sm"
      >
        <i
          className="fa-sharp fa-regular fa-triangle-exclamation text-danger shrink-0"
          aria-hidden="true"
        />
        <span className="text-muted-foreground min-w-0 flex-1">
          Reloading usually clears it. If it happens again, the browser console has the details.
        </span>
        <Button size="sm" variant="outline" onClick={() => void navigate(0)}>
          Reload
        </Button>
      </div>
    </PageContainer>
  );
}
