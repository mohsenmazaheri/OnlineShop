"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { Button, buttonClass } from "@/components/ui/Button";
import { sendJson } from "@/lib/account/client";
import { askAssistant, assistantProblem, messageTime, questionMaxLength, type AssistantView } from "@/lib/assistant/assistant";
import type { DisplayCurrency } from "@/lib/currency/display";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { AnswerBody, AnswerProducts } from "./AnswerBody";
import { AssistantPanel } from "./AssistantPanel";
import { Composer } from "./Composer";
import { Bubble, MessageBody } from "./MessageParts";

type Props = {
  locale: string;
  timeZone: string | null;
  texts: Dictionary["assistant"];
  money: DisplayCurrency;
  onClose: () => void;
};

/** Pause between looks for an answer that is written for another tab or an earlier page. */
const writingPauseMs = 2500;

/** Keeps a scrolling box at its end when something new arrives. */
function useStickToEnd(last: number) {
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (box.current) box.current.scrollTop = box.current.scrollHeight;
  }, [last]);
  return box;
}

/** What is on its way: the question just asked and the text so far. */
type Asking = { question: string; text: string };

/**
 * The assistant's window: the greeting with example questions, the conversation, and at every moment a way to a person
 * (the contact page).
 * The server knows whose conversation it is from the session or the guest's cookie. An answer goes on when the window
 * closes; it is there when it opens again.
 */
export function AssistantWindow({ locale, timeZone, texts, money, onClose }: Props) {
  const [view, setView] = useState<AssistantView | null>(null);
  const [asking, setAsking] = useState<Asking | null>(null);
  const [draft, setDraft] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [thanked, setThanked] = useState(0);
  const leaving = useRef<AbortController | null>(null);
  const messages = view?.messages ?? [];
  const waiting = asking !== null || (view?.writing ?? false);
  const box = useStickToEnd(messages.length * 10_000 + (asking ? 1 + asking.text.length : 0));

  const load = useCallback(async () => {
    const result = await sendJson<AssistantView>("GET", `/api/v1/assistant?locale=${locale}`);
    if (result.ok) setView(result.data);
    else setError(assistantProblem(result.problem, texts.errors));
  }, [locale, texts.errors]);

  useEffect(() => {
    void sendJson<AssistantView>("GET", `/api/v1/assistant?locale=${locale}`).then((result) => {
      if (result.ok) setView(result.data);
      else setError(assistantProblem(result.problem, texts.errors));
    });
    return () => leaving.current?.abort();
  }, [locale, texts.errors]);

  const elsewhere = asking === null && (view?.writing ?? false);
  useEffect(() => {
    if (!elsewhere) return;
    const timer = setInterval(() => void load(), writingPauseMs);
    return () => clearInterval(timer);
  }, [elsewhere, load]);

  async function ask(question: string): Promise<void> {
    setError(null);
    setDraft("");
    setAsking({ question, text: "" });
    leaving.current = new AbortController();
    const { signal } = leaving.current;
    const result = await askAssistant({ body: question, locale, currency: money.code }, (text) => setAsking({ question, text }), signal);
    if (signal.aborted) return;
    // The server's list is the truth: it holds the question even when no answer came.
    await load();
    setAsking(null);
    if (!result.ok) {
      setError(assistantProblem(result.problem, texts.errors));
      setDraft(question);
    }
  }

  async function startOver() {
    if (!window.confirm(texts.againConfirm)) return;
    setError(null);
    const result = await sendJson("POST", "/api/v1/assistant/end");
    if (result.ok) await load();
    else setError(assistantProblem(result.problem, texts.errors));
  }

  async function rate(number: number, helpful: boolean) {
    const result = await sendJson("PUT", `/api/v1/assistant/messages/${number}/rating`, { helpful });
    if (!result.ok) return setError(assistantProblem(result.problem, texts.errors));
    setThanked(number);
    await load();
  }

  /** On phones the window covers the page that was just opened. */
  function onOpenProduct() {
    if (window.matchMedia?.("(max-width: 767px)").matches) onClose();
  }

  const last = messages.at(-1);
  const person = (
    <a href={`/${locale}/contact`} className={buttonClass("secondary", "sm")}>
      {texts.person}
    </a>
  );

  return (
    <AssistantPanel
      title={texts.title}
      close={texts.close}
      onClose={onClose}
      actions={
        messages.length > 0 && (
          <Button variant="ghost" size="sm" disabled={waiting} onClick={() => void startOver()}>
            {texts.again}
          </Button>
        )
      }
    >
      <div ref={box} role="log" aria-label={texts.log} aria-busy={waiting} tabIndex={0} className="flex flex-1 flex-col gap-2 overflow-y-auto p-3">
        {view === null ? (
          !error && (
            <p role="status" className="text-sm text-muted">
              {texts.loading}
            </p>
          )
        ) : (
          <Bubble own={false} who={texts.assistant} meta={null}>
            <AnswerBody text={view.greeting ?? texts.greeting} />
          </Bubble>
        )}
        {view !== null && messages.length === 0 && asking === null && (
          <ul aria-label={texts.startersLabel} className="flex flex-col items-start gap-2">
            {texts.starters.map((question) => (
              <li key={question}>
                <button type="button" dir="auto" onClick={() => void ask(question)} className="min-h-9 rounded-2xl border border-primary/50 px-3 py-1.5 text-start text-sm hover:bg-primary/10">
                  {question}
                </button>
              </li>
            ))}
          </ul>
        )}
        {messages.map((m) =>
          m.fromCustomer ? (
            <Bubble key={m.number} own who={texts.you} meta={messageTime(m.sentUtc, locale, timeZone)}>
              <MessageBody body={m.body} />
            </Bubble>
          ) : (
            <div key={m.number} className="flex flex-col gap-2">
              <Bubble own={false} who={texts.assistant} meta={messageTime(m.sentUtc, locale, timeZone)}>
                <AnswerBody text={m.body || texts.unknown} />
                <AnswerProducts products={m.products} locale={locale} money={money} texts={texts} onOpen={onOpenProduct} />
              </Bubble>
              {m === last && !waiting && m.helpful === null && (
                <div role="group" aria-label={texts.helpful} className="flex flex-wrap items-center gap-2 px-1 text-xs text-muted">
                  <span>{texts.helpful}</span>
                  {([true, false] as const).map((helpful) => (
                    <button key={String(helpful)} type="button" onClick={() => void rate(m.number, helpful)} className="min-h-7 min-w-10 rounded-lg border border-border px-2 text-foreground hover:border-primary">
                      {helpful ? texts.yes : texts.no}
                    </button>
                  ))}
                </div>
              )}
              {m.number === thanked && m === last && (
                <p role="status" className="px-1 text-xs text-muted">
                  {texts.thanks}
                </p>
              )}
              {m === last && !waiting && (m.offerHuman || m.helpful === false) && <div className="px-1">{person}</div>}
            </div>
          ),
        )}
        {asking && (
          <>
            {!messages.some((m) => m === last && m.fromCustomer && m.body === asking.question) && (
              <Bubble own who={texts.you} meta={null}>
                <MessageBody body={asking.question} />
              </Bubble>
            )}
            {asking.text && (
              // Read out once it is finished, not sentence by sentence.
              <div aria-live="off" className="contents">
                <Bubble own={false} who={texts.assistant} meta={null}>
                  <AnswerBody text={asking.text} />
                </Bubble>
              </div>
            )}
          </>
        )}
        {waiting && (
          <p role="status" className="px-1 text-sm text-muted motion-safe:animate-pulse">
            {texts.writing}
          </p>
        )}
      </div>
      <div className="flex flex-col gap-2 border-t border-border p-3">
        {error && <FormAlert kind="error">{error}</FormAlert>}
        <Composer labels={{ write: texts.write, send: texts.send }} busy={waiting || view === null} value={draft} onChange={setDraft} onSend={(question) => void ask(question)} maxLength={questionMaxLength} />
        <div className="flex flex-wrap items-center gap-2">{person}</div>
        <p className="text-xs text-muted">{texts.kept}</p>
      </div>
    </AssistantPanel>
  );
}
