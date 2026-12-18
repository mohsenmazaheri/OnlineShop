import type { Metadata } from "next";
import Link from "next/link";
import { connection } from "next/server";
import { Suspense } from "react";
import { AuthCard, FormAlert } from "@/components/account/FormParts";
import { TokenAction } from "@/components/messages/TokenAction";
import { routeLocale } from "@/lib/account/page-helpers";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";
import { linkToken, unsubscribeEndpoint, unsubscribeList } from "@/lib/messages/messages";

type Props = PageProps<"/[locale]/unsubscribe">;

// The "stop these emails" link of the newsletter and the wishlist alerts: works without signing in, never indexed.
export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const dict = await getDictionary(routeLocale((await params).locale));
  return { title: dict.messages.unsubscribeTitle, robots: { index: false, follow: false }, referrer: "no-referrer" };
}

async function Unsubscribe({ locale, dict, searchParams }: { locale: Locale; dict: Dictionary; searchParams: Props["searchParams"] }) {
  await connection();
  const query = await searchParams;
  const list = unsubscribeList(query.list);
  const token = linkToken(query.token);
  const t = dict.messages;
  if (!list || !token) return <FormAlert kind="error">{t.linkMissing}</FormAlert>;
  return (
    <div className="flex flex-col gap-4">
      <p>{list === "newsletter" ? t.unsubscribeNewsletter : t.unsubscribeAlerts}</p>
      <TokenAction
        endpoint={unsubscribeEndpoint(list)}
        token={token}
        button={t.unsubscribeButton}
        done={t.unsubscribeDone}
        errors={list === "newsletter" ? t.errors : dict.account.errors}
      />
      <Link href={`/${locale}`} className="text-sm text-primary hover:underline">
        {t.backHome}
      </Link>
    </div>
  );
}

/** Turns the named emails off only when the visitor presses the button (mail scanners open links). */
export default async function UnsubscribePage({ params, searchParams }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <AuthCard title={dict.messages.unsubscribeTitle}>
      <Suspense fallback={<p role="status">…</p>}>
        <Unsubscribe locale={locale} dict={dict} searchParams={searchParams} />
      </Suspense>
    </AuthCard>
  );
}
