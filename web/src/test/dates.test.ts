import { describe, expect, it } from "vitest";

import { zoneLabel } from "@/lib/dates";

// Alberta and British Columbia stopped changing their clocks in 2026 and named the time they
// kept. A browser still calls those hours "MDT" and "PDT", which reads as daylight saving to
// someone who no longer has it.

describe("zoneLabel", () => {
  it("names Alberta's permanent time ABT, not MDT", () => {
    const december = new Date("2026-12-14T18:00:00Z");

    expect(zoneLabel(december, "America/Edmonton", 360, "MDT")).toBe("ABT");
    expect(zoneLabel(december, "Canada/Mountain", 360, "MDT")).toBe("ABT");
  });

  it("names British Columbia's permanent time PCT, not PDT", () => {
    const december = new Date("2026-12-14T18:00:00Z");

    expect(zoneLabel(december, "America/Vancouver", 420, "PDT")).toBe("PCT");
  });

  it("keeps the seasonal name for a time before the clocks stopped changing", () => {
    // Alberta's last summer of daylight saving, and British Columbia's last winter on standard time.
    expect(zoneLabel(new Date("2026-07-16T20:32:00Z"), "America/Edmonton", 360, "MDT")).toBe("MDT");
    expect(zoneLabel(new Date("2026-01-15T20:32:00Z"), "America/Vancouver", 480, "PST")).toBe(
      "PST",
    );
  });

  it("changes name at the moment the clocks would have gone back", () => {
    const before = new Date("2026-11-01T07:59:00Z");
    const after = new Date("2026-11-01T08:00:00Z");

    expect(zoneLabel(before, "America/Edmonton", 360, "MDT")).toBe("MDT");
    expect(zoneLabel(after, "America/Edmonton", 360, "MDT")).toBe("ABT");
  });

  // Old time zone data puts an Alberta winter back on standard time, an hour early. The old name
  // on the old hour at least says so.
  it("keeps the browser's name when the machine is not on the permanent offset", () => {
    const december = new Date("2026-12-14T18:00:00Z");

    expect(zoneLabel(december, "America/Edmonton", 420, "MST")).toBe("MST");
  });

  it("leaves every other zone to the browser", () => {
    const december = new Date("2026-12-14T18:00:00Z");

    expect(zoneLabel(december, "America/Denver", 420, "MST")).toBe("MST");
    expect(zoneLabel(december, "America/Regina", 360, "CST")).toBe("CST");
    expect(zoneLabel(december, undefined, 360, "GMT-6")).toBe("GMT-6");
  });
});
