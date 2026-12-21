import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter, Route, Routes } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { TooltipProvider } from "@/components/ui/tooltip";
import { ClientPage } from "@/routes/ClientPage";
import type { AlwaysDeliverTag, Client, ClientAlwaysDeliver } from "@/lib/types";

afterEach(() => vi.unstubAllGlobals());

const client: Client = {
  handle: "mailer",
  name: "Globex Mail",
  isEnabled: true,
  domains: ["mg.example.org"],
  outsideMailDomains: [],
  activeKeys: 1,
  lastUsedAt: null,
  dispatches: 0,
};

function tag(changes: Partial<AlwaysDeliverTag> & { tag: string }): AlwaysDeliverTag {
  return {
    client: "mailer",
    isConfigured: true,
    isRemoved: false,
    changedBy: null,
    changedAt: null,
    ...changes,
  };
}

const rules: ClientAlwaysDeliver = {
  mailReaches: "allowed",
  tags: [
    tag({
      tag: "email-change",
      isRemoved: true,
      changedBy: "operator/ben@example.org",
      changedAt: "2026-12-21T14:32:00Z",
    }),
    tag({
      tag: "magic-link",
      isConfigured: false,
      changedBy: "operator/ben@example.org",
      changedAt: "2026-12-21T14:32:00Z",
    }),
    tag({ tag: "password-reset" }),
  ],
};

function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "content-type": status < 400 ? "application/json" : "application/problem+json" },
  });
}

/** Answers the client page's requests, and records each change it sends. */
function serve(answers: { rules?: ClientAlwaysDeliver } = {}) {
  const puts: unknown[] = [];
  vi.stubGlobal(
    "fetch",
    vi.fn(async (input: string, init?: RequestInit) => {
      const path = new URL(input, "http://clip.test").pathname;
      if (path === "/api/operator/clients") return json([client]);
      if (path === "/api/operator/clients/mailer/keys") return json([]);
      if (path === "/api/operator/clients/mailer/always-deliver") {
        if (init?.method === "PUT") {
          puts.push(JSON.parse(String(init.body)));
          return json(answers.rules ?? rules);
        }
        return json(answers.rules ?? rules);
      }
      return json({ title: "Not Found" }, 404);
    }),
  );
  return puts;
}

function show(ui: React.ReactNode) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={queryClient}>
      <TooltipProvider>
        <MemoryRouter initialEntries={["/clients/mailer"]}>
          <Routes>
            <Route path="/clients/:handle" element={ui} />
          </Routes>
        </MemoryRouter>
      </TooltipProvider>
    </QueryClientProvider>,
  );
}

describe("ClientPage always-delivered tags", () => {
  it("lists each tag with where it came from, and says what the tags do here", async () => {
    serve();
    show(<ClientPage />);

    expect(await screen.findByText("Default, from configuration")).toBeInTheDocument();
    expect(screen.getByText("magic-link")).toHaveClass("font-mono");
    expect(screen.getByText(/^Added by ben@example.org, 2026-12-21/)).toBeInTheDocument();
    expect(screen.getByText("email-change")).toHaveClass("line-through");
    expect(screen.getByText(/^Default, removed by ben@example.org/)).toBeInTheDocument();
    expect(
      screen.getByText(/even someone not on this environment's allow-list/),
    ).toBeInTheDocument();
  });

  it("says the tags change nothing where every message is delivered", async () => {
    serve({ rules: { ...rules, mailReaches: "everyone" } });
    show(<ClientPage />);

    expect(await screen.findByText(/so these tags change nothing here/)).toBeInTheDocument();
  });

  it("saves a default taken away without asking", async () => {
    const user = userEvent.setup();
    const puts = serve();
    show(<ClientPage />);

    await user.click(await screen.findByRole("button", { name: "Edit tags" }));
    const dialog = screen.getByRole("dialog");
    const row = within(dialog).getByText("password-reset").closest("li")!;
    await user.click(within(row as HTMLElement).getByRole("button", { name: "Remove" }));
    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    await vi.waitFor(() => expect(puts).toEqual([{ tags: ["magic-link"] }]));
  });

  it("asks before a new tag lets mail past the allow-list", async () => {
    const user = userEvent.setup();
    const puts = serve();
    show(<ClientPage />);

    await user.click(await screen.findByRole("button", { name: "Edit tags" }));
    await user.type(screen.getByLabelText("Tag to add"), " invite {Enter}");
    await user.click(screen.getByRole("button", { name: "Save changes" }));

    expect(
      screen.getByRole("heading", { name: "Deliver this tag past the allow-list?" }),
    ).toBeInTheDocument();
    expect(screen.getByText(/every real person in it gets the mail/)).toBeInTheDocument();
    expect(puts).toEqual([]);

    await user.click(screen.getByRole("button", { name: "Deliver past the allow-list" }));

    await vi.waitFor(() =>
      expect(puts).toEqual([{ tags: ["magic-link", "password-reset", "invite"] }]),
    );
  });

  it("puts the defaults back, which counts as a new tag when one was taken away", async () => {
    const user = userEvent.setup();
    const puts = serve();
    show(<ClientPage />);

    await user.click(await screen.findByRole("button", { name: "Edit tags" }));
    await user.click(screen.getByRole("button", { name: "Restore defaults" }));
    await user.click(screen.getByRole("button", { name: "Save changes" }));
    await user.click(screen.getByRole("button", { name: "Deliver past the allow-list" }));

    await vi.waitFor(() => expect(puts).toEqual([{ tags: ["email-change", "password-reset"] }]));
  });
});
