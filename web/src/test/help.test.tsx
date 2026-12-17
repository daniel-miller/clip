import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router";
import { describe, expect, it } from "vitest";
import { HelpMenu, licenceUrl, repositoryUrl } from "@/components/HelpMenu";

async function open(isOperator: boolean) {
  render(
    <MemoryRouter>
      <HelpMenu isOperator={isOperator} />
    </MemoryRouter>,
  );
  await userEvent.setup().click(screen.getByRole("button", { name: "Help" }));
}

describe("HelpMenu", () => {
  it("offers everyone the project and its licence, in a new tab", async () => {
    await open(false);

    const project = screen.getByRole("menuitem", { name: "Project" });
    expect(project).toHaveAttribute("href", repositoryUrl);
    expect(project).toHaveAttribute("target", "_blank");
    expect(screen.getByRole("menuitem", { name: "Legal" })).toHaveAttribute("href", licenceUrl);
  });

  it("keeps the System page from anyone who is not an operator", async () => {
    await open(false);

    expect(screen.queryByRole("menuitem", { name: "System" })).not.toBeInTheDocument();
  });

  it("offers an operator the System page", async () => {
    await open(true);

    expect(screen.getByRole("menuitem", { name: "System" })).toHaveAttribute("href", "/about");
  });
});
