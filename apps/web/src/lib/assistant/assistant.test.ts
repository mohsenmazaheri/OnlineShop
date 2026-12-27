import { describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import { answerBlocks, askAssistant, assistantProblem, entersMessage, messageTime, type AssistantMessage } from "./assistant";

const message = (over: Partial<AssistantMessage> = {}): AssistantMessage => ({
  number: 2, fromCustomer: false, body: "Yes. We do.", products: [], offerHuman: false, helpful: null, sentUtc: "2026-12-23T10:00:00Z", ...over,
});
const question = { body: "Phones?", locale: "en", currency: "EUR" };

/** A stream cut at awkward places, as networks do. */
const stream = (text: string, size = 5) => {
  const bytes = new TextEncoder().encode(text);
  return new ReadableStream<Uint8Array>({
    start(controller) {
      for (let i = 0; i < bytes.length; i += size) controller.enqueue(bytes.slice(i, i + size));
      controller.close();
    },
  });
};
const data = (event: object) => `data: ${JSON.stringify(event)}\n\n`;

describe("askAssistant", () => {
  it("shows the text as it grows and ends with the finished message", async () => {
    const fetchImpl = vi.fn(async () => new Response(stream(`: reading\n\n${data({ type: "text", text: "Let me see." })}${data({ type: "restart" })}${data({ type: "text", text: "بله." })}: still here\n\n${data({ type: "text", text: " داریم." })}${data({ type: "done", message: message() })}`)));
    const shown: string[] = [];
    const result = await askAssistant(question, (text) => shown.push(text), undefined, fetchImpl as typeof fetch);
    expect(shown).toEqual(["Let me see.", "", "بله.", "بله. داریم."]);
    expect(result).toEqual({ ok: true, data: message() });
    const [path, init] = fetchImpl.mock.calls[0] as unknown as [string, RequestInit];
    expect(path).toBe("/api/v1/assistant/messages");
    expect(JSON.parse(String(init.body))).toEqual(question);
  });

  it("reports a refusal, a failed answer and a broken connection", async () => {
    const ask = (response: () => Promise<Response>) => askAssistant(question, () => {}, undefined, response as unknown as typeof fetch);
    expect(await ask(async () => new Response(JSON.stringify({ code: "assistant.limit" }), { status: 429 }))).toMatchObject({ ok: false, problem: { status: 429, code: "assistant.limit" } });
    expect(await ask(async () => new Response(stream(data({ type: "error", code: "assistant.failed" }))))).toMatchObject({ ok: false, problem: { code: "assistant.failed" } });
    expect(await ask(async () => new Response(stream(data({ type: "text", text: "Half" }))))).toMatchObject({ ok: false, problem: { code: "network" } });
    expect(await ask(async () => Promise.reject(new Error("offline")))).toMatchObject({ ok: false, problem: { code: "network" } });
  });
});

describe("assistantProblem", () => {
  it("tells the day's limit from asking too fast", () => {
    const texts = en.assistant.errors;
    expect(assistantProblem({ status: 429, code: "assistant.limit", fieldErrors: {} }, texts)).toBe(texts.limit);
    expect(assistantProblem({ status: 429, fieldErrors: {} }, texts)).toBe(texts.too_many_requests);
  });
});

describe("answerBlocks", () => {
  it("parts a list from the sentence above it and makes headings bold", () => {
    expect(answerBlocks("### Phones\nWe have:\n- **A**: 5 €\n- B\nAnything else?")).toEqual([
      { kind: "p", text: "**Phones**\nWe have:" },
      { kind: "ul", items: ["**A**: 5 €", "B"] },
      { kind: "p", text: "Anything else?" },
    ]);
    expect(answerBlocks("1. One\n2. Two")).toEqual([{ kind: "ol", items: ["One", "Two"] }]);
  });
});

describe("messageTime", () => {
  const now = new Date("2026-12-23T18:00:00Z");
  it("is today's time in the shop's time zone, with the day for earlier messages", () => {
    expect(messageTime("2026-12-23T09:05:00Z", "de", null, now)).toMatch(/^0?9:05$/);
    expect(messageTime("2026-12-23T09:05:00Z", "de", "Asia/Tehran", now)).toBe("12:35");
    expect(messageTime("2026-12-20T09:05:00Z", "de", "Asia/Tehran", now)).toContain("20.");
    expect(messageTime("2026-12-23T09:05:00Z", "fa", "Asia/Tehran", now)).toMatch(/۱۲:۳۵/);
    expect(messageTime("nonsense", "en", null, now)).toBe("");
  });
});

describe("entersMessage", () => {
  const key = { key: "Enter", shiftKey: false, isComposing: false };
  it("sends on Enter only where that is what people expect", () => {
    expect(entersMessage(key, false)).toBe(true);
    expect(entersMessage(key, true)).toBe(false);
    expect(entersMessage({ ...key, shiftKey: true }, false)).toBe(false);
    expect(entersMessage({ ...key, isComposing: true }, false)).toBe(false);
    expect(entersMessage({ ...key, key: "a" }, false)).toBe(false);
  });
});
