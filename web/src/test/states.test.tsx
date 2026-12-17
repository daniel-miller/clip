import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { createMemoryRouter, MemoryRouter, Route, RouterProvider, Routes } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { PageError, PageSkeleton, RouteError } from "@/components/PageState";
import { TooltipProvider } from "@/components/ui/tooltip";
import { ClientPage } from "@/routes/ClientPage";
import { DispatchPage } from "@/routes/DispatchPage";
import { NotFoundPage } from "@/routes/NotFoundPage";
import type { Client } from "@/lib/types";

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "content-type": status < 400 ? "application/json" : "application/problem+json" },
  });
}

/** Serves each request from the first answer whose path matches, and counts what was asked. */
function serve(answers: Record<string, () => Response>) {
  const asked: string[] = [];
  vi.stubGlobal(
    "fetch",
    vi.fn(async (input: string) => {
      const path = new URL(input, "http://clip.test").pathname;
      asked.push(path);
      const answer = answers[path];
      return answer ? answer() : json({ title: "Not Found" }, 404);
    }),
  );
  return asked;
}

function show(path: string, pattern: string, page: React.ReactNode) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={queryClient}>
      <TooltipProvider>
        <MemoryRouter initialEntries={[path]}>
          <Routes>
            <Route path={pattern} element={page} />
          </Routes>
        </MemoryRouter>
      </TooltipProvider>
    </QueryClientProvider>,
  );
}

describe("PageError", () => {
  it("offers to try again only when it is given a way to", async () => {
    const user = userEvent.setup();
    const retry = vi.fn();

    const { rerender } = render(<PageError error={new Error("The server went away.")} />);
    expect(screen.getByRole("alert")).toHaveTextContent("The server went away.");
    expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();

    rerender(<PageError error={new Error("The server went away.")} onRetry={retry} />);
    await user.click(screen.getByRole("button", { name: "Try again" }));

    expect(retry).toHaveBeenCalledOnce();
  });
});

describe("PageSkeleton", () => {
  it("tells assistive technology the page is still loading", () => {
    render(<PageSkeleton />);
    expect(screen.getByLabelText("Loading")).toHaveAttribute("aria-busy", "true");
  });
});

describe("RouteError", () => {
  it("replaces the router's own screen when a page throws, and offers a reload", async () => {
    vi.spyOn(console, "error").mockImplementation(() => {});

    function Broken(): React.ReactNode {
      throw new Error("Cannot read the dispatch's state.");
    }

    const router = createMemoryRouter([
      { path: "/", element: <Broken />, errorElement: <RouteError /> },
    ]);
    render(<RouterProvider router={router} />);

    expect(
      await screen.findByRole("heading", { name: "This page stopped working" }),
    ).toBeInTheDocument();
    expect(screen.getByText("Cannot read the dispatch's state.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reload" })).toBeInTheDocument();
  });
});

describe("NotFoundPage", () => {
  it("leads back to the dispatches", () => {
    render(
      <MemoryRouter>
        <NotFoundPage />
      </MemoryRouter>,
    );

    expect(screen.getByRole("heading", { name: "Page not found" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Back to dispatches" })).toHaveAttribute(
      "href",
      "/dispatches",
    );
  });
});

describe("DispatchPage", () => {
  const id = "11111111-1111-1111-1111-111111111111";
  const path = `/api/operator/dispatches/${id}`;

  it("says a dispatch the server does not have is not found, and offers no retry", async () => {
    serve({ [path]: () => json({ title: "No such dispatch" }, 404) });
    show(`/dispatches/${id}`, "/dispatches/:dispatchId", <DispatchPage />);

    expect(await screen.findByRole("heading", { name: "Dispatch not found" })).toBeInTheDocument();
    expect(screen.getByText(id)).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Dispatches" })).toHaveAttribute("href", "/dispatches");
  });

  it("names what failed to load, and asks the server again when told to", async () => {
    const user = userEvent.setup();
    const asked = serve({ [path]: () => json({ title: "Service unavailable" }, 503) });
    show(`/dispatches/${id}`, "/dispatches/:dispatchId", <DispatchPage />);

    expect(
      await screen.findByRole("heading", { name: "Couldn't load the dispatch" }),
    ).toBeInTheDocument();
    expect(screen.getByRole("alert")).toHaveTextContent("Service unavailable");

    await user.click(screen.getByRole("button", { name: "Try again" }));

    await vi.waitFor(() => expect(asked.filter((x) => x === path)).toHaveLength(2));
  });
});

describe("ClientPage", () => {
  const client: Client = {
    handle: "mailer",
    name: "Mailer",
    isEnabled: true,
    domains: ["mg.example.org"],
    outsideMailDomains: [],
    activeKeys: 1,
    lastUsedAt: null,
    dispatches: 0,
  };

  it("says a handle no client has is not found", async () => {
    serve({ "/api/operator/clients": () => json([client]) });
    show("/clients/nobody", "/clients/:handle", <ClientPage />);

    expect(await screen.findByRole("heading", { name: "Client not found" })).toBeInTheDocument();
    expect(screen.getByText("nobody")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });
});
