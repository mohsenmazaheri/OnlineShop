"use client";

import { useId, type FormEvent, type KeyboardEvent } from "react";
import { Button } from "@/components/ui/Button";
import { entersMessage } from "@/lib/assistant/assistant";

type Props = {
  labels: { write: string; send: string };
  onSend: (body: string) => void;
  busy: boolean;
  value: string;
  onChange: (value: string) => void;
  maxLength: number;
};

/** The box of the assistant's window: Enter sends (Shift+Enter starts a line; touch keyboards keep Enter for lines). */
export function Composer({ labels, onSend, busy, value, onChange, maxLength }: Props) {
  const id = useId();

  function send() {
    const text = value.trim();
    if (text !== "" && !busy) onSend(text);
  }

  function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    send();
  }

  function onKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    const touch = window.matchMedia?.("(pointer: coarse)").matches ?? false;
    if (!entersMessage({ key: event.key, shiftKey: event.shiftKey, isComposing: event.nativeEvent.isComposing }, touch)) return;
    event.preventDefault();
    send();
  }

  return (
    <form method="post" onSubmit={onSubmit} className="flex items-end gap-2">
      <label htmlFor={id} className="sr-only">
        {labels.write}
      </label>
      <textarea
        id={id}
        name="body"
        dir="auto"
        rows={2}
        maxLength={maxLength}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        onKeyDown={onKeyDown}
        placeholder={labels.write}
        className="min-w-0 flex-1 resize-none rounded-xl border border-border bg-surface px-3 py-2 text-base outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
      />
      <Button type="submit" disabled={busy || value.trim() === ""} aria-busy={busy}>
        {labels.send}
      </Button>
    </form>
  );
}
