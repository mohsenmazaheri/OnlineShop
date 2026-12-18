import Link from "next/link";
import type { ReactNode } from "react";
import { share, type ChannelReport, type SearchTermsReport } from "@/lib/admin/analytics";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";
import { formatMoney, formatNumber, formatPercent } from "@/lib/i18n/format-money";
import { nativeLanguageName } from "@/lib/i18n/display-names";
import { TableScroll } from "@/components/ui/TableScroll";

type Texts = Dictionary["admin"];

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <div className="flex flex-col gap-1 rounded-xl bg-surface-muted p-3">
      <span className="text-xs text-muted">{label}</span>
      <span className="text-lg font-bold tabular-nums">{value}</span>
    </div>
  );
}

/** One titled report block of the marketing pages. */
export function Panel({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="flex flex-col gap-3 rounded-2xl border border-border bg-surface p-4">
      <h2 className="text-base font-bold">{title}</h2>
      {children}
    </section>
  );
}

function Table({ label, headers, children }: { label: string; headers: string[]; children: ReactNode }) {
  return (
    <TableScroll label={label}>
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
        <tbody>{children}</tbody>
      </table>
    </TableScroll>
  );
}

const cell = "py-2 text-end tabular-nums";
/** Texts typed in a campaign link (often Latin in an RTL page): isolated, wrapped, and spaced from the next column. */
const firstLabel = "py-2 pe-3 text-start break-all";
const label = "py-2 ps-3 text-end break-all";
const dash = (value: string | null | undefined) => value ?? "—";

/**
 * Orders per channel and campaign in a period: placed, paid, and the paid ones' total in the base currency, with a
 * bar of each channel's share of the sales (the number is beside it, so the bar is not the only carrier).
 */
export function ChannelReportView({ locale, texts, report }: { locale: string; texts: Texts; report: ChannelReport }) {
  const number = (n: number) => formatNumber(n, locale);
  const money = (n: number) => formatMoney(n, report.currency, locale);
  return (
    <div className="flex flex-col gap-4">
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
        <Stat label={texts.channelsOrders} value={number(report.orders)} />
        <Stat label={texts.channelsPaid} value={number(report.paidOrders)} />
        <Stat label={texts.channelsSales} value={money(report.sales)} />
      </div>
      <Panel title={report.firstTouch ? texts.channelsByFirst : texts.channelsByLast}>
        {report.channels.length === 0 ? (
          <p className="text-sm text-muted">{texts.analyticsEmpty}</p>
        ) : (
          <Table label={report.firstTouch ? texts.channelsByFirst : texts.channelsByLast} headers={[texts.channelsChannel, texts.channelsOrders, texts.channelsPaid, texts.channelsSales, texts.channelsShare]}>
            {report.channels.map((c) => {
              const part = share(c.sales, report.sales);
              return (
                <tr key={c.channel} className="border-t border-border">
                  <th scope="row" className="py-2 text-start font-normal">
                    {texts.channels[c.channel]}
                  </th>
                  <td className={cell}>{number(c.orders)}</td>
                  <td className={cell}>{number(c.paidOrders)}</td>
                  <td className={cell}>{money(c.sales)}</td>
                  <td className={`${cell} w-40`}>
                    <span className="flex items-center justify-end gap-2">
                      <span className="h-2 w-20 overflow-hidden rounded-full bg-surface-muted" aria-hidden>
                        <span className="block h-full rounded-full bg-primary" style={{ width: `${part * 100}%` }} />
                      </span>
                      {formatPercent(part, locale)}
                    </span>
                  </td>
                </tr>
              );
            })}
          </Table>
        )}
        <p className="text-xs text-muted">{texts.channelsNote}</p>
      </Panel>
      <Panel title={texts.channelsCampaigns}>
        {report.campaigns.length === 0 ? (
          <p className="text-sm text-muted">{texts.channelsNoCampaigns}</p>
        ) : (
          <Table label={texts.channelsCampaigns} headers={[texts.channelsSource, texts.channelsMedium, texts.channelsCampaign, texts.channelsOrders, texts.channelsPaid, texts.channelsSales]}>
            {report.campaigns.map((c) => (
              <tr key={`${c.source}|${c.medium}|${c.campaign}|${c.channel}`} className="border-t border-border">
                <td className={firstLabel}>
                  <bdi>{dash(c.source)}</bdi>
                </td>
                <td className={label}>
                  <bdi>{dash(c.medium)}</bdi>
                </td>
                <td className={label}>
                  <bdi>{dash(c.campaign)}</bdi>
                </td>
                <td className={cell}>{number(c.orders)}</td>
                <td className={cell}>{number(c.paidOrders)}</td>
                <td className={cell}>{money(c.sales)}</td>
              </tr>
            ))}
          </Table>
        )}
      </Panel>
    </div>
  );
}

/** What customers searched for: the most searched phrases and those that found nothing (with a link to try them). */
export function SearchTermsView({ locale, texts, report }: { locale: string; texts: Texts; report: SearchTermsReport }) {
  const number = (n: number) => formatNumber(n, locale);
  const rows = (list: SearchTermsReport["top"]) =>
    list.map((t) => (
      <tr key={`${t.locale}|${t.term}`} className="border-t border-border">
        <td className="py-2">
          <Link href={`/${t.locale}/search?q=${encodeURIComponent(t.term)}`} className="hover:text-primary">
            <bdi>{t.term}</bdi>
          </Link>
        </td>
        <td className="py-2 text-end">{nativeLanguageName(t.locale)}</td>
        <td className={cell}>{number(t.searches)}</td>
        <td className={cell}>{number(t.zeroResults)}</td>
        <td className="py-2 text-end">{formatDate(t.lastSearchedUtc, locale)}</td>
      </tr>
    ));
  const headers = [texts.searchTerm, texts.searchLanguage, texts.searchSearches, texts.searchZero, texts.searchLast];
  return (
    <div className="flex flex-col gap-4">
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
        <Stat label={texts.searchTerms} value={number(report.terms)} />
        <Stat label={texts.searchSearches} value={number(report.searches)} />
        <Stat label={texts.searchZero} value={number(report.zeroResults)} />
      </div>
      <div className="grid gap-4 xl:grid-cols-2">
        <Panel title={texts.searchNotFound}>
          {report.notFound.length === 0 ? <p className="text-sm text-muted">{texts.analyticsEmpty}</p> : <Table label={texts.searchNotFound} headers={headers}>{rows(report.notFound)}</Table>}
          <p className="text-xs text-muted">
            {texts.searchHint}{" "}
            <Link href={`/${locale}/admin/seo#synonyms`} className="text-primary underline">
              {texts.searchSynonyms}
            </Link>
          </p>
        </Panel>
        <Panel title={texts.searchTop}>
          {report.top.length === 0 ? <p className="text-sm text-muted">{texts.analyticsEmpty}</p> : <Table label={texts.searchTop} headers={headers}>{rows(report.top)}</Table>}
        </Panel>
      </div>
    </div>
  );
}
