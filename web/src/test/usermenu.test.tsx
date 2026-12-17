import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { UserMenu } from "@/components/UserMenu";
import type { Session } from "@/lib/types";

const ana: Session = {
  email: "ana@example.org",
  company: "acme",
  role: "operator",
  clients: [],
  isOperator: true,
  environment: "Local",
};

async function open(onSignOut = vi.fn(), session = ana) {
  const user = userEvent.setup();
  render(
    <QueryClientProvider client={new QueryClient()}>
      <UserMenu session={session} onSignOut={onSignOut} />
    </QueryClientProvider>,
  );
  await user.click(screen.getByRole("button", { name: "Account" }));
  return user;
}

afterEach(() => {
  vi.unstubAllGlobals();
  localStorage.clear();
  document.documentElement.classList.remove("dark");
});

describe("UserMenu", () => {
  it("says who is signed in, as what, and with which company", async () => {
    await open();

    const menu = screen.getByRole("menu");
    expect(menu).toHaveTextContent("ana@example.org");
    expect(menu).toHaveTextContent("Operator at acme");
  });

  it("follows the system until a theme is chosen, and remembers the choice", async () => {
    const user = await open();
    expect(screen.getByRole("menuitem", { name: /System/ })).toContainElement(
      screen.getByRole("img", { name: "Selected" }),
    );

    await user.click(screen.getByRole("menuitem", { name: /Dark/ }));

    expect(localStorage.getItem("clip.theme")).toBe("dark");
    expect(document.documentElement).toHaveClass("dark");
  });

  it("offers no other view to a person who signed in with a company", async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);

    await open();

    expect(screen.getByRole("menu")).not.toHaveTextContent("View as");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("lets a workstation's own sign-in look at Clip as a manager of a client", async () => {
    const fetchMock = vi.fn().mockImplementation(() =>
      Promise.resolve(
        new Response(JSON.stringify({ clients: ["learning", "mailer"], managerOf: [] }), {
          status: 200,
          headers: { "Content-Type": "application/json" },
        }),
      ),
    );
    vi.stubGlobal("fetch", fetchMock);

    const user = await open(vi.fn(), { ...ana, email: "dev@localhost", company: "" });

    expect(await screen.findByRole("menuitem", { name: /^Operator/ })).toContainElement(
      screen.getAllByRole("img", { name: "Selected" })[1],
    );

    await user.click(screen.getByRole("menuitem", { name: "Manager of mailer" }));

    const [url, init] = fetchMock.mock.calls.find(
      ([, i]) => (i as RequestInit | undefined)?.method === "PUT",
    ) as [string, RequestInit];
    expect(url).toBe("/api/auth/dev-view");
    expect(init.body).toBe(JSON.stringify({ managerOf: ["mailer"] }));
  });

  it("signs out", async () => {
    const onSignOut = vi.fn();
    const user = await open(onSignOut);

    await user.click(screen.getByRole("menuitem", { name: "Sign out" }));

    expect(onSignOut).toHaveBeenCalledOnce();
  });
});
