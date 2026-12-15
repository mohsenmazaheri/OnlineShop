/** Pure helpers of the admin dashboard: change against the previous period and the geometry of the daily sales chart. */

export type ChartDay = { date: string; sales: number; orders: number };

export type ChartBar = ChartDay & { x: number; y: number; width: number; height: number };

/** The change from the previous period as a share (0.25 = +25%); null when there was nothing before. */
export function change(current: number, previous: number): number | null {
  if (previous <= 0) return null;
  return (current - previous) / previous;
}

/** The smallest 1, 2, 2.5 or 5 × 10ⁿ at or above a value (the chart's top line); 1 for nothing. */
export function niceCeiling(value: number): number {
  if (!(value > 0)) return 1;
  const power = 10 ** Math.floor(Math.log10(value));
  const step = [1, 2, 2.5, 5, 10].find((s) => s * power >= value - power * 1e-9) ?? 10;
  return step * power;
}

/**
 * Bars for the days in a plot of the given size: equal slots, a 2px gap between bars, heights against the nice top;
 * a day with sales keeps at least 2px so it shows.
 */
export function chartBars(days: readonly ChartDay[], width: number, height: number): { bars: ChartBar[]; top: number } {
  const top = niceCeiling(Math.max(0, ...days.map((d) => d.sales)));
  const slot = days.length === 0 ? 0 : width / days.length;
  const bars = days.map((d, i) => {
    const h = d.sales > 0 ? Math.max(2, (d.sales / top) * height) : 0;
    return { ...d, x: i * slot + 1, y: height - h, width: Math.max(1, slot - 2), height: h };
  });
  return { bars, top };
}
