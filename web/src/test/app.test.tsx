import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { MessageFrame } from "@/components/MessageFrame";
import { StatusCounts } from "@/components/StatusBadge";
import { TooltipProvider } from "@/components/ui/tooltip";
import { ApiError, problemMessage, withQuery } from "@/lib/api";
import { plural } from "@/lib/status";

describe("withQuery", () => {
  it("leaves out blank values and trims the rest", () => {
    expect(
      withQuery("/operator/dispatches", { state: "", client: null, search: " hello ", take: 50 }),
    ).toBe("/operator/dispatches?search=hello&take=50");
  });

  it("returns the bare path when nothing is set", () => {
    expect(withQuery("/operator/dispatches", { state: "", before: undefined })).toBe(
      "/operator/dispatches",
    );
  });
});

describe("problemMessage", () => {
  it("prefers the detail the API gave over the status text", () => {
    const err = new ApiError(404, "Not Found", {
      title: "No such dispatch",
      detail: "It is gone.",
    });
    expect(problemMessage(err)).toBe("It is gone.");
    expect(problemMessage(new ApiError(404, "Not Found", { title: "No such dispatch" }))).toBe(
      "No such dispatch",
    );
    expect(problemMessage(new ApiError(500, "Internal Server Error"))).toBe(
      "Internal Server Error",
    );
  });
});

describe("plural", () => {
  it("picks the word by the count", () => {
    expect(plural(1, "recipient", "recipients")).toBe("1 recipient");
    expect(plural(20000, "recipient", "recipients")).toBe("20,000 recipients");
  });
});

describe("StatusCounts", () => {
  it("shows only the statuses that have deliveries, in the order mail moves through them", () => {
    render(
      <TooltipProvider>
        <StatusCounts counts={{ failed: 2, delivered: 1500, pending: 0 }} />
      </TooltipProvider>,
    );

    expect(screen.getByText("1,500").parentElement).toHaveTextContent("1,500delivered");
    expect(screen.getByText("2").parentElement).toHaveTextContent("2failed");
    expect(screen.queryByText(/pending/)).not.toBeInTheDocument();

    const text = document.body.textContent ?? "";
    expect(text.indexOf("delivered")).toBeLessThan(text.indexOf("failed"));
  });

  it("says so when there are none", () => {
    render(
      <TooltipProvider>
        <StatusCounts counts={{}} />
      </TooltipProvider>,
    );

    expect(screen.getByText("None")).toBeInTheDocument();
  });
});

describe("MessageFrame", () => {
  it("shows a client's html in a frame that runs no script and keeps no origin", () => {
    render(<MessageFrame html="<script>alert(1)</script><p>Hello</p>" title="Message" />);

    const frame = screen.getByTitle("Message");
    const sandbox = frame.getAttribute("sandbox") ?? "";

    expect(sandbox).not.toContain("allow-scripts");
    expect(sandbox).not.toContain("allow-same-origin");
    expect(sandbox).not.toContain("allow-forms");
    expect(frame.getAttribute("srcdoc")).toContain("<p>Hello</p>");
    // Nothing of the message is in the page itself.
    expect(document.body.querySelector("p")).toBeNull();
  });
});
