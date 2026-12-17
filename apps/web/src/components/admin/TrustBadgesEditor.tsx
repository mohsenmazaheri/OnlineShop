"use client";

import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { FormAlert, SubmitButton } from "@/components/account/FormParts";
import { Button } from "@/components/ui/Button";
import { sendJson } from "@/lib/account/client";
import { problemMessage, type ErrorTexts } from "@/lib/account/problems";
import { refreshStorefront } from "@/lib/admin/refresh";
import { badgeFromSnippet, badgesRequest, type TrustBadgeRow } from "@/lib/admin/settings";
import type { Dictionary } from "@/lib/i18n/dictionaries";

type Texts = Dictionary["admin"];

const input = "h-11 w-full rounded-xl border border-border bg-surface px-3 text-sm";
const empty: TrustBadgeRow = { name: "", linkUrl: "", imageUrl: "" };

/**
 * The trust seals in the footer (eNamad, Samandehi): name, the issuer's check page and its image address, at most six.
 * Pasting the issuer's HTML snippet into the link field fills both addresses.
 */
export function TrustBadgesEditor({ locale, texts, badges }: { locale: string; texts: Texts; badges: readonly TrustBadgeRow[] }) {
  const router = useRouter();
  const [rows, setRows] = useState<TrustBadgeRow[]>(badges.length ? [...badges] : []);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);

  const change = (index: number, value: Partial<TrustBadgeRow>) => setRows((all) => all.map((r, i) => (i === index ? { ...r, ...value } : r)));

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    setSaved(false);
    const result = await sendJson<TrustBadgeRow[]>("PUT", "/api/v1/admin/settings/badges", badgesRequest(rows));
    setBusy(false);
    if (!result.ok) {
      setError(problemMessage(result.problem, { ...texts.errors, ...texts.settingsErrors } as ErrorTexts));
      return;
    }
    setRows(result.data);
    setSaved(true);
    await refreshStorefront(locale, ["store"]);
    router.refresh();
  }

  return (
    <form method="post" onSubmit={onSubmit} className="flex flex-col gap-3" noValidate>
      <p className="text-sm text-muted">{texts.settingsBadgesHint}</p>
      {rows.length === 0 && <p className="text-sm text-muted">{texts.settingsBadgesEmpty}</p>}
      <ul className="flex flex-col gap-3">
        {rows.map((row, index) => (
          <li key={index} className="flex flex-col gap-2 rounded-xl border border-border p-3">
            <label className="flex flex-col gap-1 text-sm">
              <span>{texts.settingsBadgeName}</span>
              <input value={row.name} onChange={(e) => change(index, { name: e.target.value })} maxLength={100} className={input} />
            </label>
            <label className="flex flex-col gap-1 text-sm">
              <span>{texts.settingsBadgeLink}</span>
              <input
                value={row.linkUrl}
                dir="ltr"
                onChange={(e) => change(index, badgeFromSnippet(e.target.value) ?? { linkUrl: e.target.value })}
                className={input}
              />
            </label>
            <label className="flex flex-col gap-1 text-sm">
              <span>{texts.settingsBadgeImage}</span>
              <input value={row.imageUrl} dir="ltr" onChange={(e) => change(index, { imageUrl: e.target.value })} className={input} />
            </label>
            <div>
              <Button variant="ghost" size="sm" onClick={() => setRows((all) => all.filter((_, i) => i !== index))}>
                {texts.settingsBadgeRemove}
              </Button>
            </div>
          </li>
        ))}
      </ul>
      {error && <FormAlert kind="error">{error}</FormAlert>}
      {saved && <FormAlert kind="success">{texts.saved}</FormAlert>}
      <div className="flex flex-wrap gap-2">
        {rows.length < 6 && (
          <Button variant="secondary" onClick={() => setRows((all) => [...all, empty])}>
            {texts.settingsBadgeAdd}
          </Button>
        )}
        <SubmitButton busy={busy} label={texts.save} busyLabel="…" />
      </div>
    </form>
  );
}
