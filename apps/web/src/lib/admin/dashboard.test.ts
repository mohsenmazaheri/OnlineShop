import { describe, expect, it } from "vitest";
import { change, chartBars, niceCeiling } from "./dashboard";

describe("dashboard helpers", () => {
  it("compares with the previous period only when there was one", () => {
    expect(change(125, 100)).toBe(0.25);
    expect(change(50, 100)).toBe(-0.5);
    expect(change(10, 0)).toBeNull();
  });

  it("rounds the chart's top to a readable number", () => {
    expect([0, 1, 7, 12, 21, 30, 240, 1_000_001].map(niceCeiling)).toEqual([1, 1, 10, 20, 25, 50, 250, 2_000_000]);
  });

  it("lays the days out as bars against the top", () => {
    const days = [
      { date: "2026-12-13", sales: 0, orders: 0 },
      { date: "2026-12-14", sales: 50, orders: 1 },
      { date: "2026-12-15", sales: 0.1, orders: 1 },
      { date: "2026-12-16", sales: 100, orders: 2 },
    ];
    const { bars, top } = chartBars(days, 400, 100);
    expect(top).toBe(100);
    expect(bars.map((b) => [b.x, b.width, b.height, b.y])).toEqual([
      [1, 98, 0, 100],
      [101, 98, 50, 50],
      [201, 98, 2, 98],
      [301, 98, 100, 0],
    ]);
    expect(chartBars([], 400, 100)).toEqual({ bars: [], top: 1 });
  });
});
