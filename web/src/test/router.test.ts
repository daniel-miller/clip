import { afterEach, describe, expect, it, vi } from "vitest";
import { router } from "@/router";

afterEach(() => vi.unstubAllGlobals());

describe("router", () => {
  it("sends links saved under the old names to the new ones", async () => {
    // Node's Request refuses jsdom's AbortSignal, which is not the class it checks for. The
    // router passes one with every navigation, and a redirect never uses it.
    const NodeRequest = Request;
    vi.stubGlobal(
      "Request",
      class extends NodeRequest {
        constructor(input: RequestInfo | URL, init?: RequestInit) {
          super(input, { ...init, signal: undefined });
        }
      },
    );

    await router.navigate("/clients");
    expect(router.state.location.pathname).toBe("/apps");

    await router.navigate("/clients/mailer");
    expect(router.state.location.pathname).toBe("/apps/mailer");

    await router.navigate("/dispatches?state=held&app=mailer");
    expect(router.state.location.pathname).toBe("/mailouts");
    expect(router.state.location.search).toBe("?state=held&app=mailer");

    await router.navigate("/dispatches/d-1");
    expect(router.state.location.pathname).toBe("/mailouts/d-1");
  });
});
