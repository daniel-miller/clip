import { Skeleton } from "@/components/ui/skeleton";
import { problemMessage } from "@/lib/api";

export function PageLoading({ rows = 6 }: { rows?: number }) {
  return (
    <div className="space-y-2" aria-busy="true" aria-label="Loading">
      {Array.from({ length: rows }, (_, i) => (
        <Skeleton key={i} className="h-9 w-full" />
      ))}
    </div>
  );
}

export function PageError({ error }: { error: unknown }) {
  return (
    <div
      role="alert"
      className="border-danger/30 bg-danger/10 text-danger rounded-lg border px-4 py-3 text-sm"
    >
      {problemMessage(error)}
    </div>
  );
}

export function EmptyState({ icon, children }: { icon: string; children: React.ReactNode }) {
  return (
    <div className="text-muted-foreground flex flex-col items-center gap-2 py-12 text-center text-sm">
      <i className={`${icon} text-2xl opacity-60`} aria-hidden="true" />
      <p>{children}</p>
    </div>
  );
}

/** A label over a value, for the facts at the top of a detail page. */
export function Fact({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="min-w-0">
      <dt className="text-muted-foreground text-xs">{label}</dt>
      <dd className="mt-0.5 text-sm break-words">{children}</dd>
    </div>
  );
}
