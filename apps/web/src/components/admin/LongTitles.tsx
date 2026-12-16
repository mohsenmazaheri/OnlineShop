import Link from "next/link";
import type { components } from "@/lib/api/schema";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { nativeLanguageName } from "@/lib/i18n/display-names";
import { formatNumber } from "@/lib/i18n/format-money";

type Report = components["schemas"]["LongTitleReport"];
type Texts = Dictionary["admin"];

/**
 * Product pages whose title search results would cut, longest first, each linking to the product's editor (where the
 * search-result preview shows the same warning). Presentation only.
 */
export function LongTitles({ locale, texts, report }: { locale: string; texts: Texts; report: Report }) {
  const limit = formatNumber(report.limit, locale);
  if (report.total === 0) return <p className="text-sm text-muted">{texts.longTitlesNone.replace("{limit}", limit)}</p>;
  return (
    <div className="flex flex-col gap-3 text-sm">
      <p className="text-muted">
        {texts.longTitlesIntro.replace("{limit}", limit).replace("{count}", formatNumber(report.total, locale))}
        {report.total > report.items.length && ` ${texts.longTitlesFirst.replace("{shown}", formatNumber(report.items.length, locale))}`}
      </p>
      <ul className="flex flex-col divide-y divide-border">
        {report.items.map((item) => (
          <li key={`${item.number}-${item.locale}`} className="flex flex-wrap items-baseline gap-x-3 gap-y-1 py-2">
            <Link href={`/${locale}/admin/products/${item.number}`} className="min-w-0 flex-1 break-words underline-offset-2 hover:underline" dir="auto">
              {item.title}
            </Link>
            <span className="text-muted">{nativeLanguageName(item.locale)}</span>
            <span className="tabular-nums text-muted">{texts.longTitlesLength.replace("{length}", formatNumber(item.length, locale))}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}
