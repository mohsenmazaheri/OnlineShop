import Link from "next/link";
import { Suspense } from "react";
import { AdminShell } from "@/components/admin/AdminShell";
import { ContactMessageView } from "@/components/admin/MessagesAdmin";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getContactMessage } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/messages/[id]">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.messages.admin.inboxTitle);
}

type Props = PageProps<"/[locale]/admin/messages/[id]">;

/** One contact message; answering and closing need customers.manage. */
async function Message({ params }: Props) {
  const { locale: raw, id } = await params;
  const locale = routeLocale(raw);
  const dict = await getDictionary(locale);
  const t = dict.messages.admin;
  const user = await requirePermission(locale, "customers.view", `/${locale}/admin/messages/${id}`);
  const message = /^[0-9a-f-]{36}$/i.test(id) ? await getContactMessage(id) : null;
  return (
    <AdminShell locale={locale} texts={dict.admin} current="messages" permissions={user.permissions}>
      <Link href={`/${locale}/admin/messages`} className="text-sm text-primary hover:underline">
        {t.inboxBack}
      </Link>
      {message ? (
        <ContactMessageView locale={locale} texts={dict.messages} message={message} canManage={user.permissions.includes("customers.manage")} />
      ) : (
        <p className="text-muted">{dict.messages.errors.not_found}</p>
      )}
    </AdminShell>
  );
}

export default function MessagePage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Message {...props} />
    </Suspense>
  );
}
