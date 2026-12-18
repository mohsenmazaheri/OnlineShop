"use client";

import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { FormAlert, SubmitButton } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Badge } from "@/components/ui/Surface";
import { buttonClass } from "@/components/ui/Button";
import type { ErrorTexts } from "@/lib/account/problems";
import { addressesByLocale, feedState, feedsRequest, isFeedKey, type FeedView } from "@/lib/admin/feeds";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { fillText } from "@/lib/i18n/fill";

type Texts = Dictionary["admin"];

const tones = { on: "success", off: "neutral", unavailable: "warning" } as const;

/** An address to give a service: selectable text, and a button that copies it where the browser allows. */
function Address({ url, label, texts }: { url: string; label: string; texts: Texts }) {
  const [copied, setCopied] = useState(false);
  return (
    <div className="flex items-center gap-2">
      <input
        readOnly
        value={url}
        aria-label={label}
        dir="ltr"
        onFocus={(e) => e.currentTarget.select()}
        className="min-w-0 flex-1 rounded-lg border border-border bg-surface-muted px-2 py-1 font-mono text-xs"
      />
      <button
        type="button"
        className={buttonClass("secondary", "sm")}
        onClick={async () => {
          await navigator.clipboard?.writeText(url).catch(() => undefined);
          setCopied(true);
        }}
      >
        {copied ? texts.feedsCopied : texts.feedsCopy}
      </button>
    </div>
  );
}

/**
 * The product feeds: one switch each, and the addresses to register with each service (a file per language and
 * currency for Google and Meta, one address that Torob and Emalls call). Saving sends the switches only.
 */
export function FeedSettings({ locale, texts, feeds, languages }: { locale: string; texts: Texts; feeds: FeedView[]; languages: Record<string, string> }) {
  // Names come from the server (languageNames): Node's and the browser's ICU data differ, which would break hydration.
  const language = (locale: string) => languages[locale] ?? locale;
  const router = useRouter();
  const { busy, submit, formError } = useApiForm({ ...texts.errors, ...texts.settingsErrors } as ErrorTexts);
  const [saved, setSaved] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSaved(false);
    const result = await submit("/api/v1/admin/feeds", feedsRequest(feeds, new FormData(event.currentTarget)), "PUT");
    if (result.ok) {
      setSaved(true);
      router.refresh();
    }
  }

  return (
    <form method="post" onSubmit={onSubmit} className="flex flex-col gap-4" noValidate>
      {feeds.map((feed) => {
        const state = feedState(feed);
        const hint = isFeedKey(feed.key) ? texts.feedHints[feed.key] : null;
        return (
          <section key={feed.key} aria-labelledby={`feed-${feed.key}-title`} className="flex flex-col gap-2 rounded-xl border border-border p-4">
            <div className="flex flex-wrap items-center gap-3">
              <h3 id={`feed-${feed.key}-title`} className="font-bold">
                <bdi>{feed.name}</bdi>
              </h3>
              <Badge tone={tones[state]}>{texts.feedStates[state]}</Badge>
              <label className="ms-auto flex items-center gap-2 text-sm">
                <input type="checkbox" name={`feed-${feed.key}`} defaultChecked={feed.on} aria-label={`${feed.name}: ${texts.feedsOn}`} />
                {texts.feedsOn}
              </label>
            </div>
            {hint && <p className="text-sm text-muted">{hint}</p>}
            {!feed.available && <FormAlert kind="error">{texts.feedsUnavailable}</FormAlert>}
            {feed.kind === "Api" ? (
              <Address url={feed.addresses[0]?.url ?? ""} label={`${feed.name}: ${texts.feedsAddress}`} texts={texts} />
            ) : (
              <details>
                <summary className="cursor-pointer text-sm font-medium">
                  {fillText(texts.feedsAddresses, { count: feed.addresses.length }, locale)}
                </summary>
                <div className="mt-2 flex flex-col gap-3">
                  {addressesByLocale(feed.addresses).map((group) => (
                    <div key={group.locale} className="flex flex-col gap-1">
                      <p className="text-xs font-medium text-muted">{language(group.locale)}</p>
                      {group.addresses.map((a) => (
                        <Address key={a.url} url={a.url} label={`${feed.name}: ${language(group.locale)}, ${a.currency ?? ""}`} texts={texts} />
                      ))}
                    </div>
                  ))}
                </div>
              </details>
            )}
          </section>
        );
      })}
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      {saved && <FormAlert kind="success">{texts.saved}</FormAlert>}
      <div>
        <SubmitButton busy={busy} label={texts.save} busyLabel="…" />
      </div>
    </form>
  );
}
