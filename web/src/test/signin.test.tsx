import { render, screen } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, it } from "vitest";
import { Gate } from "@/components/Shell";
import type { Session } from "@/lib/types";

function show(session: Session | null) {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <Gate session={session} />
    </QueryClientProvider>,
  );
}

describe("Gate", () => {
  it("offers someone signed out the one way in", () => {
    show(null);

    expect(screen.getByRole("link", { name: "Sign in" })).toHaveAttribute(
      "href",
      "/api/auth/sign-in",
    );
  });

  it("tells someone who is not on the list who they are, and that they have no access", () => {
    show({
      email: "stranger@example.org",
      company: "acme",
      isOperator: false,
      environment: "Local",
    });

    expect(screen.getByText("stranger@example.org")).toBeInTheDocument();
    expect(screen.getByText(/does not have access to Clip/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Sign out" })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Sign in" })).not.toBeInTheDocument();
  });
});
