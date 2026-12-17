import { render, screen } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SignIn } from "@/components/Shell";
import type { SignInCompany } from "@/lib/types";

function offer(companies: SignInCompany[]) {
  vi.stubGlobal(
    "fetch",
    vi.fn().mockResolvedValue(
      new Response(JSON.stringify(companies), {
        status: 200,
        headers: { "content-type": "application/json" },
      }),
    ),
  );
  render(
    <QueryClientProvider client={new QueryClient()}>
      <SignIn />
    </QueryClientProvider>,
  );
}

afterEach(() => vi.unstubAllGlobals());

describe("SignIn", () => {
  it("names the one company this host offers, and signs in with it", async () => {
    offer([{ handle: "acme", name: "Acme" }]);

    const link = await screen.findByRole("link", { name: "Sign in with Acme" });
    expect(link.getAttribute("href")).toBe("/api/auth/sign-in?company=acme");
    expect(screen.getAllByRole("link")).toHaveLength(1);
  });

  it("offers a button for each company when the host offers several", async () => {
    offer([
      { handle: "acme", name: "Acme" },
      { handle: "globex", name: "Globex Mail" },
    ]);

    expect(await screen.findByRole("link", { name: "Sign in with Globex Mail" })).toBeTruthy();
    expect(screen.getAllByRole("link")).toHaveLength(2);
  });
});
