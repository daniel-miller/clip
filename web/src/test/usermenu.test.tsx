import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { UserMenu } from "@/components/UserMenu";
import type { Session } from "@/lib/types";

const ana: Session = {
  email: "ana@example.org",
  company: "acme",
  isOperator: true,
  environment: "Local",
};

async function open(onSignOut = vi.fn(), session = ana) {
  const user = userEvent.setup();
  render(<UserMenu session={session} onSignOut={onSignOut} />);
  await user.click(screen.getByRole("button", { name: "Account" }));
  return user;
}

afterEach(() => {
  vi.unstubAllGlobals();
  localStorage.clear();
  document.documentElement.classList.remove("dark");
});

describe("UserMenu", () => {
  it("says who is signed in, and with which company", async () => {
    await open();

    const menu = screen.getByRole("menu");
    expect(menu).toHaveTextContent("ana@example.org");
    expect(menu).toHaveTextContent("Signed in with acme");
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

  it("says so when it is the workstation's own sign-in", async () => {
    await open(vi.fn(), { ...ana, email: "dev@localhost", company: "" });

    expect(screen.getByRole("menu")).toHaveTextContent("Workstation sign-in");
  });

  it("signs out", async () => {
    const onSignOut = vi.fn();
    const user = await open(onSignOut);

    await user.click(screen.getByRole("menuitem", { name: "Sign out" }));

    expect(onSignOut).toHaveBeenCalledOnce();
  });
});
