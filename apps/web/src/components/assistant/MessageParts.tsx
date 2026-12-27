import type { ReactNode } from "react";

/** A message's text as written (line breaks kept, never HTML). */
export function MessageBody({ body }: { body: string }) {
  return (
    <p dir="auto" className="break-words whitespace-pre-wrap">
      {body}
    </p>
  );
}

/** One bubble: the reader's own messages at the end side, the other's at the start. */
export function Bubble({ own, who, meta, children }: { own: boolean; who: string; meta: ReactNode; children: ReactNode }) {
  return (
    <div className={`flex max-w-[85%] flex-col gap-1 rounded-2xl px-3 py-2 text-sm ${own ? "self-end bg-primary/10" : "self-start bg-surface-muted"}`}>
      <span className="sr-only">{who}: </span>
      {children}
      <span className="text-xs text-muted">{meta}</span>
    </div>
  );
}
