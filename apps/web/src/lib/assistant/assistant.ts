import { parseProblem, problemMessage, messageFor, type ErrorTexts, type Problem } from "@/lib/account/problems";
import type { ApiResult } from "@/lib/account/client";
import type { components } from "@/lib/api/schema";
import { parseBlocks, type Block } from "@/lib/content/markdown";

export type AssistantView = components["schemas"]["AssistantView"];
export type AssistantMessage = components["schemas"]["AssistantMessageView"];
type AssistantEvent = components["schemas"]["AssistantEvent"];

/** The longest question the API takes. */
export const questionMaxLength = 500;

/**
 * Asks the assistant. The answer comes as server-sent events over a POST (EventSource only knows GET): `onText` gets the
 * whole text so far, the result is the finished message. A connection that breaks on the way is a "network" problem; the
 * shop still finishes and keeps the answer.
 */
export async function askAssistant(
  question: { body: string; locale: string; currency: string },
  onText: (text: string) => void,
  signal?: AbortSignal,
  fetchImpl: typeof fetch = fetch,
): Promise<ApiResult<AssistantMessage>> {
  try {
    const response = await fetchImpl("/api/v1/assistant/messages", {
      method: "POST",
      credentials: "same-origin",
      headers: { "Content-Type": "application/json", Accept: "text/event-stream" },
      body: JSON.stringify(question),
      signal,
    });
    if (!response.ok || !response.body) return failed(parseProblem(response.status, await response.json().catch(() => null)));
    let shown = "";
    for await (const event of readEvents(response.body)) {
      if (event.type === "text") onText((shown += event.text ?? ""));
      else if (event.type === "restart") onText((shown = ""));
      else if (event.type === "done" && event.message) return { ok: true, data: event.message };
      else if (event.type === "error") return failed({ status: 409, code: event.code ?? undefined, fieldErrors: {} });
    }
  } catch {
    // Left, or the connection broke.
  }
  return failed({ status: 0, code: "network", fieldErrors: {} });
}

function failed(problem: Problem): ApiResult<AssistantMessage> {
  return { ok: false, problem };
}

/** The events of a stream; comments (the heartbeat) and broken lines are skipped. */
async function* readEvents(body: ReadableStream<Uint8Array>): AsyncGenerator<AssistantEvent> {
  const reader = body.getReader();
  const decoder = new TextDecoder();
  let rest = "";
  try {
    for (;;) {
      const { done, value } = await reader.read();
      if (done) return;
      rest += decoder.decode(value, { stream: true });
      const parts = rest.split("\n\n");
      rest = parts.pop() ?? "";
      for (const part of parts) {
        if (!part.startsWith("data: ")) continue;
        try {
          yield JSON.parse(part.slice(6)) as AssistantEvent;
        } catch {
          // Not ours.
        }
      }
    }
  } finally {
    void reader.cancel().catch(() => undefined);
  }
}

/** What to tell the visitor: the assistant's own reason first (the day's limit is a 429 too, but waiting a minute does not help). */
export function assistantProblem(problem: Problem, texts: ErrorTexts): string {
  return problem.code ? messageFor(problem.code, texts) : problemMessage(problem, texts);
}

/**
 * An answer as blocks. Models write a list right under its sentence and like headings: a list starts its own block, and
 * a heading is a bold line (a bubble has no headings).
 */
export function answerBlocks(text: string): Block[] {
  const isItem = (line: string) => /^\s*([-*]|\d+[.)])\s+/.test(line);
  const lines: string[] = [];
  for (const line of text.replace(/\r\n?/g, "\n").split("\n")) {
    const plain = line.replace(/^\s*#{1,6}\s+(.*\S)\s*$/, (_, title: string) => `**${title.replaceAll("**", "")}**`);
    const before = lines.at(-1);
    if (before !== undefined && before.trim() !== "" && plain.trim() !== "" && isItem(before) !== isItem(plain)) lines.push("");
    lines.push(plain);
  }
  return parseBlocks(lines.join("\n"));
}

/**
 * The time of a message (today) or its day and time, in the reader's language and the shop's time zone (null = UTC):
 * the same clock as the orders and the shop's emails.
 */
export function messageTime(iso: string, locale: string, timeZone: string | null, now = new Date()): string {
  const at = new Date(iso);
  if (Number.isNaN(at.getTime())) return "";
  const zone = timeZone ?? "UTC";
  const day = new Intl.DateTimeFormat("en", { dateStyle: "short", timeZone: zone });
  const today = day.format(at) === day.format(now);
  return new Intl.DateTimeFormat(locale, { ...(today ? {} : { day: "numeric", month: "short" }), hour: "numeric", minute: "2-digit", timeZone: zone }).format(at);
}

/** Whether Enter in the message box sends it: not with Shift, not while an input method is composing a word, and not on touch keyboards. */
export function entersMessage(event: { key: string; shiftKey: boolean; isComposing: boolean }, touch: boolean): boolean {
  return event.key === "Enter" && !event.shiftKey && !event.isComposing && !touch;
}
