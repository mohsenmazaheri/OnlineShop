"use client";

import dynamic from "next/dynamic";
import { usePathname } from "next/navigation";
import { useCallback, useRef, useState } from "react";
import { useCompare } from "@/components/compare/useCompare";
import { Icon } from "@/components/ui/Icon";
import type { DisplayCurrency } from "@/lib/currency/display";
import type { Dictionary } from "@/lib/i18n/dictionaries";

/** The window comes only when somebody presses the button. */
const AssistantWindow = dynamic(() => import("./AssistantWindow").then((m) => m.AssistantWindow), { ssr: false });

type Props = { locale: string; timeZone: string | null; texts: Dictionary["assistant"]; money: DisplayCurrency };

/**
 * The round button in the corner of every storefront page that opens the AI assistant (a link to the contact page
 * without JavaScript), above the phone's tab bar and the comparison bar. Not in the admin panel. Reads the URL, so the
 * layout renders it inside <Suspense>.
 */
export function AssistantLauncher({ locale, timeZone, texts, money }: Props) {
  const pathname = usePathname();
  const { state } = useCompare();
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLAnchorElement>(null);
  const close = useCallback(() => {
    setOpen(false);
    button.current?.focus();
  }, []);
  if (pathname?.startsWith(`/${locale}/admin`)) return null;

  const raised = state.list.length > 0 || state.notice !== null;
  return (
    <aside aria-label={texts.title} className="print:hidden">
      <a
        ref={button}
        href={`/${locale}/contact`}
        aria-label={texts.open}
        title={texts.open}
        aria-expanded={open}
        role="button"
        onClick={(event) => {
          event.preventDefault();
          setOpen(!open);
        }}
        onKeyDown={(event) => {
          if (event.key !== " ") return;
          event.preventDefault();
          setOpen(!open);
        }}
        className={`fixed end-4 z-40 flex size-14 items-center justify-center rounded-full bg-primary text-primary-foreground shadow-lg hover:opacity-90 md:bottom-4 ${
          raised ? "bottom-[calc(9rem+env(safe-area-inset-bottom))]" : "bottom-[calc(4.75rem+env(safe-area-inset-bottom))]"
        }`}
      >
        <Icon name="message" size={26} />
      </a>
      {open && <AssistantWindow locale={locale} timeZone={timeZone} texts={texts} money={money} onClose={close} />}
    </aside>
  );
}
