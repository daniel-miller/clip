import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter, useLocation } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { Pager } from "@/components/SearchPage";
import { DispatchesPage } from "@/routes/DispatchesPage";
import type { Client, Session } from "@/lib/types";

afterEach(() => vi.unstubAllGlobals());

describe("Pager", () => {
  function pager(page: number, onPage = vi.fn()) {
    render(<Pager page={page} totalPages={4} start={26} end={50} onPage={onPage} />);
    return { onPage, box: screen.getByRole("textbox", { name: "Page number" }) };
  }

  it("goes to the page typed once Enter is pressed, and no further than the last", async () => {
    const user = userEvent.setup();
    const { onPage, box } = pager(2);

    await user.clear(box);
    await user.type(box, "9");
    expect(onPage).not.toHaveBeenCalled();

    await user.keyboard("{Enter}");
    expect(onPage).toHaveBeenCalledWith(4);
  });

  it("puts the page back when what was typed is not a number", async () => {
    const user = userEvent.setup();
    const { onPage, box } = pager(2);

    await user.clear(box);
    await user.type(box, "abc");
    await user.tab();

    expect(onPage).not.toHaveBeenCalled();
    expect(box).toHaveValue("2");
  });

  it("offers no page before the first", () => {
    pager(1);

    expect(screen.getByRole("button", { name: "Previous" })).toBeDisabled();
    expect(screen.getByText("Showing 26-50")).toBeInTheDocument();
  });
});

describe("DispatchesPage", () => {
  const session: Session = {
    email: "ana@example.org",
    company: "acme",
    isOperator: true,
    environment: "Local",
  };

  const clients: Partial<Client>[] = [
    { handle: "mailer", name: "Mailer" },
    { handle: "learning", name: "Learning" },
  ];

  function json(body: unknown) {
    return new Response(JSON.stringify(body), {
      status: 200,
      headers: { "content-type": "application/json" },
    });
  }

  /** The dispatch list requests, as the query strings they were made with. */
  function serve() {
    const asked: URLSearchParams[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: string) => {
        const url = new URL(input, "http://clip.test");
        if (url.pathname === "/api/auth/session") return json(session);
        if (url.pathname === "/api/operator/clients") return json(clients);
        asked.push(url.searchParams);
        return json({ items: [], total: 0, page: 1, pageSize: 25 });
      }),
    );
    return asked;
  }

  function Address() {
    return <output aria-label="Address">{useLocation().search}</output>;
  }

  function show(entry: string) {
    const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={queryClient}>
        <MemoryRouter initialEntries={[entry]}>
          <DispatchesPage />
          <Address />
        </MemoryRouter>
      </QueryClientProvider>,
    );
  }

  const listed = (asked: URLSearchParams[]) => asked.filter((q) => q.get("pageSize") === "25");

  it("chips each filter in the address, and asks for the first page of 25", async () => {
    const asked = serve();
    show("/dispatches?state=held&app=mailer");

    expect(await screen.findByRole("button", { name: /Held/ })).toBeInTheDocument();
    expect(await screen.findByRole("button", { name: /Mailer/ })).toBeInTheDocument();

    const first = listed(asked)[0];
    expect(first.get("state")).toBe("held");
    expect(first.get("client")).toBe("mailer");
    expect(first.get("page")).toBe("1");
  });

  it("still reads the app filter from an address saved under its old name, and clears it", async () => {
    const user = userEvent.setup();
    const asked = serve();
    show("/dispatches?client=mailer");

    await user.click(await screen.findByRole("button", { name: /Mailer/ }));

    expect(listed(asked)[0].get("client")).toBe("mailer");
    await waitFor(() => expect(screen.getByLabelText("Address")).toHaveTextContent(/^$/));
  });

  it("removes one filter with its chip and leaves the other", async () => {
    const user = userEvent.setup();
    serve();
    show("/dispatches?state=held&app=mailer&page=3");

    await user.click(await screen.findByRole("button", { name: /Held/ }));

    // Back to the first page as well: page 3 of the old result means nothing in the new one.
    await waitFor(() =>
      expect(screen.getByLabelText("Address")).toHaveTextContent(/^\?app=mailer$/),
    );
  });

  it("clears every filter at once", async () => {
    const user = userEvent.setup();
    serve();
    show("/dispatches?state=held&app=mailer&search=invoice");

    await user.click(await screen.findByRole("button", { name: "Clear all" }));

    await waitFor(() => expect(screen.getByLabelText("Address")).toBeEmptyDOMElement());
    expect(screen.queryByText("Filters")).not.toBeInTheDocument();
  });

  it("says a filtered empty list is filtered, and offers the way back", async () => {
    serve();
    show("/dispatches?state=held");

    expect(await screen.findByText("No dispatch matches these filters")).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "Clear all" })).toHaveLength(2);
  });
});
