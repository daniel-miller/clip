import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router";
import { describe, expect, it } from "vitest";
import { HelpMenu, licenceUrl, repositoryUrl } from "@/components/HelpMenu";

async function open() {
  render(
    <MemoryRouter>
      <HelpMenu />
    </MemoryRouter>,
  );
  await userEvent.setup().click(screen.getByRole("button", { name: "Help" }));
}

describe("HelpMenu", () => {
  it("offers everyone the project and its licence, in a new tab", async () => {
    await open();

    const project = screen.getByRole("menuitem", { name: "Project" });
    expect(project).toHaveAttribute("href", repositoryUrl);
    expect(project).toHaveAttribute("target", "_blank");
    expect(screen.getByRole("menuitem", { name: "Legal" })).toHaveAttribute("href", licenceUrl);
  });

  it("offers the System and Settings pages", async () => {
    await open();

    expect(screen.getByRole("menuitem", { name: "System" })).toHaveAttribute("href", "/about");
    expect(screen.getByRole("menuitem", { name: "Settings" })).toHaveAttribute("href", "/settings");
  });
});
