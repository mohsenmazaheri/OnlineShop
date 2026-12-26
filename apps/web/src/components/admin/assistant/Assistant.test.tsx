// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import { AssistantConversation, AssistantQuestions, AssistantReport, AssistantState, AssistantTabs, type AssistantOverview } from "./AssistantAdmin";
import { AssistantTexts } from "./AssistantTexts";

const refresh = vi.hoisted(() => vi.fn());
vi.mock("next/navigation", () => ({ useRouter: () => ({ refresh }) }));

const texts = en.admin.assistant;
const at = "2026-12-23T10:00:00Z";
const overview = (over: Partial<AssistantOverview> = {}): AssistantOverview => ({
  available: true, model: "qwen3.5:4b", health: "Ready", days: 30, questions: 12, answers: 10, unanswered: 3, failed: 2, helpful: 3, notHelpful: 1,
  averageSeconds: 9, inputTokens: 1000, outputTokens: 200, texts: [], ...over,
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("the assistant's panel", () => {
  it("shows the texts tab only to those who may change them", () => {
    const { rerender } = render(<AssistantTabs locale="en" texts={texts} current="questions" canManage={false} />);
    expect(screen.getAllByRole("link")).toHaveLength(1);
    rerender(<AssistantTabs locale="en" texts={texts} current="texts" canManage />);
    expect(screen.getByRole("link", { name: texts.tabs.texts }).getAttribute("aria-current")).toBe("page");
  });

  it("says what is wrong when nobody gets an answer", () => {
    const { rerender } = render(<AssistantState overview={overview()} locale="en" texts={texts} />);
    expect(screen.getByText("Ready. Model: qwen3.5:4b")).toBeTruthy();
    expect(screen.queryByRole("alert")).toBeNull();
    rerender(<AssistantState overview={overview({ health: "ModelMissing" })} locale="en" texts={texts} />);
    expect(screen.getByRole("alert").textContent).toContain("qwen3.5:4b");
    rerender(<AssistantState overview={overview({ available: false, health: "Unreachable" })} locale="en" texts={texts} />);
    expect(screen.getByText(texts.off)).toBeTruthy();
  });

  it("reports the last days", () => {
    render(<AssistantReport overview={overview()} locale="en" texts={texts} />);
    expect(screen.getByText("75% (3/4)")).toBeTruthy();
    expect(screen.getByText("9 s")).toBeTruthy();
    cleanup();
    render(<AssistantReport overview={overview({ helpful: 0, notHelpful: 0, averageSeconds: null })} locale="en" texts={texts} />);
    expect(screen.getAllByText("—")).toHaveLength(2);
  });

  it("lists the questions with a filter and leads to each conversation", () => {
    const items = [{ conversationId: "c1", question: "Do you repair?", locale: "en", askedUtc: at, answered: false, helpful: false }];
    render(<AssistantQuestions page={{ items, total: 1, page: 1, pageSize: 30 }} filter="Unanswered" locale="en" timeZone="UTC" texts={texts} pagerTexts={en.messages.admin} />);
    const link = screen.getByRole("link", { name: /Do you repair/ });
    expect(link.getAttribute("href")).toBe("/en/admin/assistant/conversations/c1");
    expect(link.textContent).toContain(texts.notAnswered);
    expect(link.textContent).toContain(texts.notHelped);
    expect(screen.getByRole("link", { name: texts.filters.NotHelpful }).getAttribute("href")).toBe("/en/admin/assistant?status=NotHelpful");
    expect(screen.getByRole("link", { name: texts.filters.Unanswered }).getAttribute("aria-current")).toBe("page");
  });

  it("shows a conversation; the customer's page only with the permission", () => {
    const conversation = {
      id: "c1", customerId: "u1", locale: "en", startedUtc: at,
      messages: [
        { number: 1, fromCustomer: true, body: "Do you repair?", products: [], offerHuman: false, helpful: null, sentUtc: at },
        { number: 2, fromCustomer: false, body: "", products: [], offerHuman: true, helpful: false, sentUtc: at },
      ],
    };
    const money = { code: "EUR", symbol: "€", decimals: 2, roundingStep: 0.01, rate: 1, isBase: true, base: "EUR" };
    const props = { conversation, locale: "en", texts, chatTexts: en.assistant, money };
    const { rerender } = render(<AssistantConversation {...props} timeZone="UTC" canSeeCustomer />);
    expect(screen.getByRole("link", { name: texts.customer }).getAttribute("href")).toBe("/en/admin/customers/u1");
    expect(screen.getByText(en.assistant.unknown)).toBeTruthy();
    rerender(<AssistantConversation {...props} timeZone="UTC" canSeeCustomer={false} />);
    expect(screen.queryByRole("link")).toBeNull();
  });

  it("saves the greeting and the facts of every language", async () => {
    const fetchImpl = vi.fn(async () => new Response("[]"));
    vi.stubGlobal("fetch", fetchImpl);
    const values = [{ locale: "en", greeting: "Hi", knowledge: "" }, { locale: "de", greeting: "", knowledge: "" }];
    render(<AssistantTexts values={values} names={{ en: "English", de: "Deutsch" }} texts={texts} errors={en.assistant.errors} />);
    expect(screen.getByRole("group", { name: "Deutsch" })).toBeTruthy();
    fireEvent.change(screen.getAllByLabelText(texts.knowledge)[0], { target: { value: " We wrap gifts. " } });
    fireEvent.click(screen.getByRole("button", { name: texts.save }));
    expect(await screen.findByText(texts.saved)).toBeTruthy();
    const [path, init] = fetchImpl.mock.calls[0] as unknown as [string, RequestInit];
    expect([path, init.method]).toEqual(["/api/v1/admin/assistant/texts", "PUT"]);
    expect(JSON.parse(String(init.body))).toEqual({ texts: [{ locale: "en", greeting: "Hi", knowledge: "We wrap gifts." }, { locale: "de", greeting: "", knowledge: "" }] });
    expect(refresh).toHaveBeenCalled();
  });
});
