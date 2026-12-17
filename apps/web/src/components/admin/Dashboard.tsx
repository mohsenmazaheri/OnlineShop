import Link from "next/link";
import type { ReactNode } from "react";
import { OrderStatusBadge } from "@/components/orders/OrderDetails";
import type { DashboardView } from "@/lib/account/session";
import { change, chartBars } from "@/lib/admin/dashboard";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";
import { formatCompact, formatMoney, formatNumber, formatPercent } from "@/lib/i18n/format-money";
import { formatOrderNumber } from "@/lib/orders/format";

type Props = { locale: string; texts: Dictionary["admin"]; orderTexts: Dictionary["orders"]; data: DashboardView };

const fill = (text: string, values: Record<string, string>) => Object.entries(values).reduce((t, [k, v]) => t.replace(`{${k}}`, v), text);
const day = (date: string, locale: string) => formatDate(`${date}T12:00:00Z`, locale);

function Panel({ title, children, action }: { title: string; children: ReactNode; action?: ReactNode }) {
  return (
    <section className="flex flex-col gap-3 rounded-2xl border border-border bg-surface p-4">
      <div className="flex items-center justify-between gap-2">
        <h2 className="text-base font-bold">{title}</h2>
        {action}
      </div>
      {children}
    </section>
  );
}

function Stat({ label, value, note, tone }: { label: string; value: string; note?: string; tone?: "success" | "danger" }) {
  return (
    <div className="flex flex-col gap-1 rounded-xl bg-surface-muted p-3">
      <span className="text-xs text-muted">{label}</span>
      <span className="text-lg font-bold tabular-nums">{value}</span>
      {note && <span className={`text-xs ${tone === "success" ? "text-success" : tone === "danger" ? "text-danger" : "text-muted"}`}>{note}</span>}
    </div>
  );
}

const W = 600;
const H = 160;

/** Invoiced sales per day: one bar per day (a single series, so no legend), a hover title per day and a table for screen readers. */
function SalesChart({ locale, texts, days, money }: { locale: string; texts: Props["texts"]; days: NonNullable<DashboardView["sales"]>["days"]; money: (n: number) => string }) {
  const { bars, top } = chartBars(days, W, H);
  const axis = (n: number) => formatCompact(n, locale);
  const label = (b: (typeof bars)[number]) =>
    fill(texts.dashboardChartDay, { date: day(b.date, locale), amount: money(b.sales), count: formatNumber(b.orders, locale) });
  return (
    <figure className="flex flex-col gap-1">
      <figcaption className="text-sm font-medium">{texts.dashboardChart}</figcaption>
      <div className="flex gap-2" dir="ltr">
        <div className="flex w-16 shrink-0 flex-col justify-between text-end text-[11px] text-muted tabular-nums" style={{ height: H }} aria-hidden>
          <span>{axis(top)}</span>
          <span>{axis(top / 2)}</span>
          <span>{axis(0)}</span>
        </div>
        <div className="flex min-w-0 flex-1 flex-col gap-1">
          <svg viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="none" className="h-40 w-full overflow-visible" role="img" aria-label={texts.dashboardChart}>
            {[0, H / 2, H].map((y) => (
              <line key={y} x1={0} x2={W} y1={y} y2={y} className="stroke-border" strokeWidth={1} vectorEffect="non-scaling-stroke" />
            ))}
            {bars.map((b) => (
              <g key={b.date} className="group">
                {b.height > 0 && <rect x={b.x} y={b.y} width={b.width} height={b.height} rx={Math.min(4, b.width / 2)} className="fill-primary group-hover:opacity-70" />}
                {/* The whole column is the hover target, larger than the bar. */}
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
        <caption>{texts.dashboardChart}</caption>
        <tbody>
          {bars.map((b) => (
            <tr key={b.date}>
              <th scope="row">{day(b.date, locale)}</th>
              <td>{money(b.sales)}</td>
              <td>{formatNumber(b.orders, locale)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </figure>
  );
}

/**
 * The admin start page: sales with the daily chart, what waits for someone, best sellers and the latest orders.
 * Parts the staff member may not see arrive empty and are left out. Presentation only, works without JavaScript.
 */
export function DashboardPanel({ locale, texts, orderTexts, data }: Props) {
  const admin = (path: string) => `/${locale}/admin${path}`;
  const { sales, orders, stock, reviewsPending } = data;
  const money = (n: number) => formatMoney(n, sales?.currency ?? "", locale);
  const delta = sales ? change(sales.last30, sales.previous30) : null;

  const todo: { label: string; count: number; href?: string }[] = [
    ...(orders
      ? [
          { label: texts.dashboardAwaitingPayment, count: orders.awaitingPayment, href: admin("/orders?status=Pending") },
          { label: texts.dashboardToShip, count: orders.toShip, href: admin("/orders?status=Paid") },
          { label: texts.dashboardPickup, count: orders.readyForPickup, href: admin("/orders?status=Paid") },
          { label: texts.dashboardReturnsRequested, count: orders.returnsRequested },
          { label: texts.dashboardReturnsToReceive, count: orders.returnsToReceive },
        ]
      : []),
    ...(reviewsPending !== null ? [{ label: texts.dashboardReviews, count: reviewsPending, href: admin("/reviews") }] : []),
    ...(stock
      ? [
          { label: texts.dashboardLowStock, count: stock.lowStock, href: admin("/inventory?onlyLow=true") },
          { label: texts.dashboardOutOfStock, count: stock.outOfStock, href: admin("/inventory?onlyOut=true") },
        ]
      : []),
  ];

  return (
    <div className="flex flex-col gap-4">
      {sales && (
        <Panel title={texts.dashboardSales}>
          <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
            <Stat label={texts.dashboardToday} value={money(sales.today)} note={fill(texts.dashboardOrders, { count: formatNumber(sales.todayOrders, locale) })} />
            <Stat
              label={texts.dashboardLast30}
              value={money(sales.last30)}
              note={delta === null ? texts.dashboardNoPrevious : fill(texts.dashboardVsPrevious, { change: `${delta > 0 ? "+" : ""}${formatPercent(delta, locale)}` })}
              tone={delta === null ? undefined : delta >= 0 ? "success" : "danger"}
            />
            <Stat label={texts.dashboardAverage} value={money(sales.averageOrder)} note={fill(texts.dashboardOrders, { count: formatNumber(sales.last30Orders, locale) })} />
            <Stat label={texts.dashboardRefunds} value={money(sales.refunds30)} />
          </div>
          <SalesChart locale={locale} texts={texts} days={sales.days} money={money} />
          <p className="text-xs text-muted">{fill(texts.dashboardSalesNote, { currency: sales.currency })}</p>
        </Panel>
      )}
      <div className="grid gap-4 xl:grid-cols-2">
        {todo.length > 0 && (
          <Panel title={texts.dashboardTodo}>
            <ul className="flex flex-col divide-y divide-border">
              {todo.map((t) => {
                const body = (
                  <>
                    <span>{t.label}</span>
                    <span className={`min-w-8 rounded-full px-2 py-0.5 text-center text-sm font-bold ${t.count > 0 ? "bg-primary/10 text-foreground" : "text-muted"}`}>
                      {formatNumber(t.count, locale)}
                    </span>
                  </>
                );
                return (
                  <li key={t.label}>
                    {t.href && t.count > 0 ? (
                      <Link href={t.href} className="flex items-center justify-between gap-2 py-2 hover:text-primary">
                        {body}
                      </Link>
                    ) : (
                      <span className={`flex items-center justify-between gap-2 py-2 ${t.count > 0 ? "" : "text-muted"}`}>{body}</span>
                    )}
                  </li>
                );
              })}
            </ul>
          </Panel>
        )}
        {sales && (
          <Panel title={texts.dashboardTop}>
            {sales.topProducts.length === 0 ? (
              <p className="text-sm text-muted">{texts.dashboardNoSales}</p>
            ) : (
              <ol className="flex flex-col divide-y divide-border">
                {sales.topProducts.map((p) => (
                  <li key={p.productId}>
                    <Link href={admin(`/products/${p.productNumber}`)} className="flex items-center justify-between gap-2 py-2 hover:text-primary">
                      <span className="min-w-0 truncate">{p.name}</span>
                      <span className="flex shrink-0 flex-col items-end text-sm">
                        <span className="font-bold tabular-nums">{money(p.revenue)}</span>
                        <span className="text-xs text-muted">{fill(texts.dashboardSold, { count: formatNumber(p.quantity, locale) })}</span>
                      </span>
                    </Link>
                  </li>
                ))}
              </ol>
            )}
          </Panel>
        )}
        {orders && (
          <Panel
            title={texts.dashboardRecent}
            action={
              <Link href={admin("/orders")} className="text-sm text-primary hover:underline">
                {texts.dashboardAllOrders}
              </Link>
            }
          >
            {orders.recent.length === 0 ? (
              <p className="text-sm text-muted">{orderTexts.empty}</p>
            ) : (
              <ul className="flex flex-col divide-y divide-border">
                {orders.recent.map((o) => (
                  <li key={o.number}>
                    <Link href={admin(`/orders/${o.number}`)} className="flex items-center gap-2 py-2 hover:text-primary">
                      <span className="flex min-w-0 flex-1 flex-col">
                        <span className="flex flex-wrap items-center gap-2">
                          <span className="font-bold">{orderTexts.orderNumber.replace("{number}", formatOrderNumber(o.number, locale))}</span>
                          <OrderStatusBadge status={o.status} texts={orderTexts} />
                        </span>
                        <span className="truncate text-xs text-muted">
                          {formatDate(o.orderedUtc, locale)} · {o.recipientName}
                        </span>
                      </span>
                      <span className="shrink-0 text-sm font-bold">{formatMoney(o.total, o.currency, locale, { symbol: o.currencySymbol })}</span>
                    </Link>
                  </li>
                ))}
              </ul>
            )}
          </Panel>
        )}
      </div>
    </div>
  );
}
