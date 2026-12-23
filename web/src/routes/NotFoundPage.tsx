import { Link } from "react-router";
import { Button } from "@/components/ui/button";
import { PageContainer } from "@/components/ui/page-container";
import { PageHeader } from "@/components/ui/page-header";

export function NotFoundPage() {
  return (
    <PageContainer width="narrow">
      <PageHeader title="Page not found" subtitle="Nothing lives at this address" />
      <Button asChild variant="outline">
        <Link to="/mailouts">
          <i className="fa-sharp fa-regular fa-arrow-left" aria-hidden="true" />
          Back to mailouts
        </Link>
      </Button>
    </PageContainer>
  );
}
