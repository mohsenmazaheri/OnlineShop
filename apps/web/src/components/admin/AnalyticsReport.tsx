import Link from "next/link";
import type { ReactNode } from "react";
import { pageHref, pageLabel, visitBars, type AnalyticsReport } from "@/lib/admin/analytics";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";
import { formatCompact, formatMoney, formatNumber, formatPercent } from "@/lib/i18n/format-money";

type Texts = Dictionary["admin"];

const W = 600;
const H = 160;
const day = (date: string, locale: string) => formatDate(`${date}T12:00:00Z`, locale);
const fill = (text: string, values: Record<string, string>) => Object.entries(values).reduce((t, [k, v]) => t.replace(`{${k}}`, v), text);

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <div className="flex flex-col gap-1 rounded-xl bg-surface-muted p-3">
      <span className="text-xs text-muted">{label}</span>
      <span className="text-lg font-bold tabular-nums">{value}</span>
    </div>
  );
}

function Panel({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="flex flex-col gap-3 rounded-2xl border border-border bg-surface p-4">
      <h2 className="text-base font-bold">{title}</h2>
      {children}
    </section>
  );
}

/**
 * The shop's own statistics for a period: totals, visits per day (one series, so no legend; a hover title per day
 * and a table for screen readers), the most viewed pages and the sites visitors came from. Presentation only.
 */
export function AnalyticsReportView({ locale, texts, report }: { locale: string; texts: Texts; report: AnalyticsReport }) {
  const number = (n: number) => formatNumber(n, locale);
  const money = (n: number) => formatMoney(n, report.currency, locale);
  const { bars, top } = visitBars(report.days, W, H);
  const label = (b: (typeof bars)[number]) => fill(texts.analyticsChartDay, { date: day(b.date, locale), visits: number(b.sales), orders: number(b.orders) });

  return (
    <div className="flex flex-col gap-4">
      <div className="grid grid-cols-2 gap-3 md:grid-cols-5">
        <Stat label={texts.analyticsViews} value={number(report.views)} />
        <Stat label={texts.analyticsVisits} value={number(report.visits)} />
        <Stat label={texts.analyticsOrders} value={number(report.orders)} />
        <Stat label={texts.analyticsSales} value={money(report.sales)} />
        <Stat label={texts.analyticsConversion} value={report.conversion == null ? "—" : formatPercent(report.conversion, locale)} />
      </div>

      <Panel title={texts.analyticsChart}>
        <figure className="flex flex-col gap-1">
          <div className="flex gap-2" dir="ltr">
            <div className="flex w-12 shrink-0 flex-col justify-between text-end text-[11px] text-muted tabular-nums" style={{ height: H }} aria-hidden>
              <span>{formatCompact(top, locale)}</span>
              <span>{formatCompact(top / 2, locale)}</span>
              <span>{formatCompact(0, locale)}</span>
            </div>
            <div className="flex min-w-0 flex-1 flex-col gap-1">
              <svg viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="none" className="h-40 w-full overflow-visible" role="img" aria-label={texts.analyticsChart}>
                {[0, H / 2, H].map((y) => (
                  <line key={y} x1={0} x2={W} y1={y} y2={y} className="stroke-border" strokeWidth={1} vectorEffect="non-scaling-stroke" />
                ))}
                {bars.map((b) => (
                  <g key={b.date} className="group">
                    {b.height > 0 && <rect x={b.x} y={b.y} width={b.width} height={b.height} rx={Math.min(4, b.width / 2)} className="fill-primary group-hover:opacity-70" />}
                    <rect x={b.x - 1} y={0} width={b.width + 2} height={H} fill="transparent">
                      <title>{label(b)}</title>
                    </rect>
                  </g>
                ))}
              </svg>
              <div className="flex justify-between text-[11px] text-muted" aria-hidden>
                {[bars[0], bars[Math.floor(bars.length / 2)], bars[bars.length - 1]].filter(Boolean).map((b) => (
                  <span key={b.date}>{day(b.date, locale)}</span>
                ))}
              </div>
            </div>
          </div>
          <table className="sr-only">
            <caption>{texts.analyticsChart}</caption>
            <tbody>
              {report.days.map((d) => (
                <tr key={d.day}>
                  <th scope="row">{day(d.day, locale)}</th>
                  <td>{number(d.views)}</td>
                  <td>{number(d.visits)}</td>
                  <td>{number(d.orders)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </figure>
        <p className="text-xs text-muted">{texts.analyticsNote}</p>
      </Panel>

      <div className="grid gap-4 md:grid-cols-2">
        <Panel title={texts.analyticsPages}>
          <TopTable
            rows={report.pages.map((p) => ({ key: p.target, label: pageLabel(p.target, p.title, texts.analyticsHome), href: pageHref(locale, p.target), a: p.views, b: p.visits }))}
            headers={[texts.analyticsPage, texts.analyticsViews, texts.analyticsLandings]}
            empty={texts.analyticsEmpty}
            number={number}
          />
        </Panel>
        <Panel title={texts.analyticsReferrers}>
          <TopTable
            rows={report.referrers.map((r) => ({ key: r.target, label: r.target, a: r.visits }))}
            headers={[texts.analyticsSite, texts.analyticsVisits]}
            empty={texts.analyticsEmpty}
            number={number}
          />
        </Panel>
      </div>
    </div>
  );
}

function TopTable({ rows, headers, empty, number }: { rows: { key: string; label: string; href?: string; a: number; b?: number }[]; headers: string[]; empty: string; number: (n: number) => string }) {
  if (rows.length === 0) return <p className="text-sm text-muted">{empty}</p>;
  return (
    <table className="w-full text-sm">
      <thead>
        <tr className="text-xs text-muted">
          {headers.map((h, i) => (
            <th key={h} scope="col" className={`pb-2 font-normal ${i === 0 ? "text-start" : "text-end"}`}>
              {h}
            </th>
          ))}
        </tr>
      </thead>
      <tbody>
        {rows.map((r) => (
          <tr key={r.key} className="border-t border-border">
            <td className="py-2 break-all">
              {r.href ? (
                <Link href={r.href} className="hover:text-primary">
                  {r.label}
                </Link>
              ) : (
                <bdi dir="ltr">{r.label}</bdi>
              )}
            </td>
            <td className="py-2 text-end tabular-nums">{number(r.a)}</td>
            {r.b !== undefined && <td className="py-2 text-end tabular-nums">{number(r.b)}</td>}
          </tr>
        ))}
      </tbody>
    </table>
  );
}
