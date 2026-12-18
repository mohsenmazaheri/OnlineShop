import type { Metadata } from "next";
import Link from "next/link";
import { connection } from "next/server";
import { Suspense } from "react";
import { AuthCard, FormAlert } from "@/components/account/FormParts";
import { TokenAction } from "@/components/messages/TokenAction";
import { routeLocale } from "@/lib/account/page-helpers";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";
import { linkToken } from "@/lib/messages/messages";

type Props = PageProps<"/[locale]/newsletter/confirm">;

// The page of the confirmation email's link: private, never indexed, the token never sent on.
export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const dict = await getDictionary(routeLocale((await params).locale));
  return { title: dict.messages.confirmTitle, robots: { index: false, follow: false }, referrer: "no-referrer" };
}

async function Confirm({ locale, dict, searchParams }: { locale: Locale; dict: Dictionary; searchParams: Props["searchParams"] }) {
  await connection();
  const token = linkToken((await searchParams).token);
  const t = dict.messages;
  if (!token) return <FormAlert kind="error">{t.linkMissing}</FormAlert>;
  return (
    <div className="flex flex-col gap-4">
      <p>{t.confirmText}</p>
      <TokenAction endpoint="/api/v1/newsletter/confirm" token={token} button={t.confirmButton} done={t.confirmDone} errors={t.errors} />
      <Link href={`/${locale}`} className="text-sm text-primary hover:underline">
        {t.backHome}
      </Link>
    </div>
  );
}

/** Confirms a newsletter subscription only when the visitor presses the button (mail scanners open links). */
export default async function NewsletterConfirmPage({ params, searchParams }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <AuthCard title={dict.messages.confirmTitle}>
      <Suspense fallback={<p role="status">…</p>}>
        <Confirm locale={locale} dict={dict} searchParams={searchParams} />
      </Suspense>
    </AuthCard>
  );
}
