import { Link } from "react-router";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";

export function NotFoundPage() {
  return (
    <PageContainer width="narrow">
      <PageHeader title="Page not found" subtitle="Nothing lives at this address" />
      <p className="text-sm">
        <Link to="/" className="text-link hover:underline">
          Go to the dispatches.
        </Link>
      </p>
    </PageContainer>
  );
}
