"use client";

import Link from "next/link";
import { useEffect, useState, useSyncExternalStore } from "react";
import { Button } from "@/components/ui/Button";
import {
  consentChangedEvent,
  consentCookieString,
  consentOpenEvent,
  needsChoice,
  readConsent,
  type ConsentChoice,
} from "@/lib/consent/consent";

type Texts = { title: string; text: string; acceptAll: string; necessaryOnly: string; privacy: string; settings: string };

function subscribe(onChange: () => void) {
  window.addEventListener(consentChangedEvent, onChange);
  return () => window.removeEventListener(consentChangedEvent, onChange);
}

/** The saved choice in the browser; "server" while rendering on the server (the banner never renders there). */
export function useConsent(): ConsentChoice | null | "server" {
  return useSyncExternalStore(subscribe, () => readConsent(document.cookie), () => "server" as const);
}

/** Saves the visitor's choice and tells the page (optional tags listen for it). */
export function saveConsent(choice: ConsentChoice) {
  document.cookie = consentCookieString(choice, window.location.protocol === "https:");
  window.dispatchEvent(new CustomEvent(consentChangedEvent, { detail: choice }));
}

/**
 * The cookie banner, when the shop asks for consent (store setting) and the visitor has not chosen yet, or after
 * "cookie settings" in the footer. Both answers are equally easy; nothing optional runs before "accept all". Without
 * JavaScript nothing optional can run, so the banner is browser-only and floats above the page (no layout shift).
 */
export function CookieBanner({ required, texts, privacyHref }: { required: boolean; texts: Texts; privacyHref: string | null }) {
  const choice = useConsent();
  const [reopened, setReopened] = useState(false);

  useEffect(() => {
    const open = () => setReopened(true);
    window.addEventListener(consentOpenEvent, open);
    return () => window.removeEventListener(consentOpenEvent, open);
  }, []);

  if (!required || choice === "server" || !(reopened || needsChoice(required, choice))) return null;

  const choose = (value: ConsentChoice) => {
    saveConsent(value);
    setReopened(false);
  };

  return (
    <section
      aria-labelledby="cookie-banner-title"
      className="fixed inset-x-0 bottom-[calc(3.75rem+env(safe-area-inset-bottom))] z-50 px-3 pb-3 md:bottom-0 print:hidden"
    >
      <div className="mx-auto flex max-w-3xl flex-col gap-3 rounded-2xl border border-border bg-surface p-4 text-sm text-foreground shadow-lg md:flex-row md:items-end">
        <div className="flex flex-1 flex-col gap-1">
          <h2 id="cookie-banner-title" className="text-base font-bold">
            {texts.title}
          </h2>
          <p className="text-muted">
            {texts.text}{" "}
            {privacyHref && (
              <Link href={privacyHref} className="text-primary underline">
                {texts.privacy}
              </Link>
            )}
          </p>
        </div>
        <div className="flex shrink-0 flex-wrap gap-2">
          <Button variant="secondary" onClick={() => choose("necessary")} aria-pressed={choice === "necessary"}>
            {texts.necessaryOnly}
          </Button>
          <Button variant="secondary" onClick={() => choose("all")} aria-pressed={choice === "all"}>
            {texts.acceptAll}
          </Button>
        </div>
      </div>
    </section>
  );
}

/** "Cookie settings" in the footer: shows the banner again so the visitor can change or withdraw the choice. */
export function CookieSettingsButton({ label, className }: { label: string; className?: string }) {
  return (
    <button type="button" className={className} onClick={() => window.dispatchEvent(new Event(consentOpenEvent))}>
      {label}
    </button>
  );
}
