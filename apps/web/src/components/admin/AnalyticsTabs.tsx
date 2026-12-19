import Link from "next/link";
import type { ReactNode } from "react";
import { buttonClass } from "@/components/ui/Button";
import { analyticsTabs, type AnalyticsTab } from "@/lib/admin/analytics";
import { adminHref } from "@/lib/admin/sections";
import type { Dictionary } from "@/lib/i18n/dictionaries";

type Texts = Dictionary["admin"];

/** The analytics pages as tabs (visits, channels, search, 404). Plain links: works without JavaScript. */
export function AnalyticsTabs({ locale, texts, current }: { locale: string; texts: Texts; current: AnalyticsTab }) {
  return (
    <nav aria-label={texts.analyticsTabsLabel} className="flex flex-wrap gap-2 print:hidden">
      {analyticsTabs.map(({ tab, path }) => (
        <Link
          key={tab}
          href={adminHref(locale, `/analytics${path}`)}
          aria-current={tab === current ? "page" : undefined}
          className="rounded-full border border-border px-4 py-1.5 text-sm hover:border-primary aria-[current=page]:border-primary aria-[current=page]:bg-primary aria-[current=page]:text-primary-foreground"
        >
          {texts.analyticsTabs[tab]}
        </Link>
      ))}
    </nav>
  );
}

const input = "h-11 rounded-xl border border-border bg-surface px-3 text-sm";

/** The period of a report as a GET form (works without JavaScript); extra fields go in children. */
export function PeriodForm({ texts, from, to, children }: { texts: Texts; from?: string; to?: string; children?: ReactNode }) {
  return (
    <form method="get" className="flex flex-wrap items-end gap-3">
      <label className="flex flex-col gap-1 text-sm">
        <span>{texts.analyticsFrom}</span>
        <input type="date" name="from" defaultValue={from ?? ""} dir="ltr" className={input} />
      </label>
      <label className="flex flex-col gap-1 text-sm">
        <span>{texts.analyticsTo}</span>
        <input type="date" name="to" defaultValue={to ?? ""} dir="ltr" className={input} />
      </label>
      {children}
      <button type="submit" className={buttonClass("secondary")}>
        {texts.analyticsShow}
      </button>
    </form>
  );
}

/** The period form's input style, for extra selects a report adds inside {@link PeriodForm}. */
export const periodSelect = input;
