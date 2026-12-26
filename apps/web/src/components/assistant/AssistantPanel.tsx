"use client";

import { useEffect, useId, useRef, type KeyboardEvent, type ReactNode } from "react";
import { Icon } from "@/components/ui/Icon";

type Props = { title: string; close: string; onClose: () => void; actions?: ReactNode; children: ReactNode };

/** The window in the corner (the whole screen on phones): a heading, its buttons and the content. Takes the focus when it opens. */
export function AssistantPanel({ title, close, onClose, actions, children }: Props) {
  const id = useId();
  const panel = useRef<HTMLDivElement>(null);
  useEffect(() => panel.current?.focus(), []);

  /** Escape closes; on phones the window covers the page, so Tab stays inside it. */
  function onKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key === "Escape") {
      event.stopPropagation();
      onClose();
      return;
    }
    if (event.key !== "Tab" || !window.matchMedia?.("(max-width: 767px)").matches || !panel.current) return;
    const stops = [...panel.current.querySelectorAll<HTMLElement>("a[href]:not([tabindex='-1']), button:not([disabled]), input:not([tabindex='-1']), textarea, [tabindex='0']")];
    if (stops.length === 0) return;
    const edge = event.shiftKey ? stops[0] : stops[stops.length - 1];
    if (document.activeElement !== edge && !(event.shiftKey && document.activeElement === panel.current)) return;
    event.preventDefault();
    (event.shiftKey ? stops[stops.length - 1] : stops[0]).focus();
  }

  return (
    <div
      ref={panel}
      role="dialog"
      aria-labelledby={id}
      tabIndex={-1}
      onKeyDown={onKeyDown}
      className="fixed inset-0 z-50 flex flex-col border-border bg-surface text-start outline-none md:inset-auto md:end-4 md:bottom-4 md:h-[min(38rem,calc(100dvh-2rem))] md:w-96 md:rounded-2xl md:border md:shadow-2xl"
    >
      <div className="flex items-center gap-2 border-b border-border px-4 py-2">
        <h2 id={id} className="flex-1 font-bold">
          {title}
        </h2>
        {actions}
        <button type="button" onClick={onClose} aria-label={close} title={close} className="flex size-11 items-center justify-center rounded-lg hover:bg-surface-muted">
          <Icon name="close" size={20} />
        </button>
      </div>
      {children}
    </div>
  );
}
