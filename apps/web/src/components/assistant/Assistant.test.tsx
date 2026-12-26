// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { AssistantMessage, AssistantView } from "@/lib/assistant/assistant";
import en from "@/lib/i18n/dictionaries/en.json";
import { AnswerBody } from "./AnswerBody";
import { AssistantLauncher } from "./AssistantLauncher";
import { AssistantWindow } from "./AssistantWindow";
import { Composer } from "./Composer";

const path = vi.hoisted(() => ({ now: "/en" }));
vi.mock("next/navigation", () => ({ usePathname: () => path.now }));

const texts = en.assistant;
const money = { code: "EUR", symbol: "€", decimals: 2, roundingStep: 0.01, rate: 1, isBase: true, base: "EUR" };
const product = { number: 7, slug: "orvia", name: "Orvia 5", price: 499, compareAtPrice: null, imageUrl: null, inStock: false } as unknown as AssistantMessage["products"][number];
const message = (number: number, fromCustomer: boolean, body: string, over: Partial<AssistantMessage> = {}): AssistantMessage => ({
  number, fromCustomer, body, products: [], offerHuman: false, helpful: null, sentUtc: "2026-12-23T10:00:00Z", ...over,
});
const empty: AssistantView = { greeting: null, signedIn: false, writing: false, messages: [] };
const talk: AssistantView = { ...empty, messages: [message(1, true, "Any phones?"), message(2, false, "Yes: **Orvia 5**.", { products: [product] })] };
const data = (event: object) => `data: ${JSON.stringify(event)}\n\n`;

const view = "GET /api/v1/assistant?locale=en";
let answers: Record<string, { status?: number; body: unknown }[]>;
let calls: { key: string; body: unknown }[];

beforeEach(() => {
  calls = [];
  answers = { [view]: [{ body: empty }] };
  vi.stubGlobal("fetch", async (path: string, init: RequestInit = {}) => {
    const key = `${init.method ?? "GET"} ${path}`;
    calls.push({ key, body: typeof init.body === "string" ? JSON.parse(init.body) : undefined });
    const known = answers[key];
    const answer = known && known.length > 1 ? known.shift()! : known?.[0];
    return new Response(typeof answer?.body === "string" ? answer.body : JSON.stringify(answer?.body ?? null), { status: answer?.status ?? 200 });
  });
  vi.stubGlobal("confirm", () => true);
});
afterEach(() => {
  cleanup();
  window.localStorage.clear();
  vi.unstubAllGlobals();
});

const sent = (key: string) => calls.filter((c) => c.key === key).map((c) => c.body);
const openWindow = () => render(<AssistantWindow locale="en" timeZone="UTC" texts={texts} money={money} onClose={() => {}} />);

describe("AssistantWindow", () => {
  it("greets, takes an example question and shows the answer with its products", async () => {
    answers[view] = [{ body: empty }, { body: talk }];
    answers["POST /api/v1/assistant/messages"] = [{ body: data({ type: "text", text: "Yes" }) + data({ type: "done", message: talk.messages[1] }) }];
    openWindow();
    expect(await screen.findByText(texts.greeting)).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: texts.starters[0] }));
    const link = await screen.findByRole("link", { name: /Orvia 5/ });
    expect(link.getAttribute("href")).toBe("/en/p/7/orvia");
    expect(link.textContent).toContain("499");
    expect(link.textContent).toContain(texts.outOfStock);
    expect(sent("POST /api/v1/assistant/messages")).toEqual([{ body: texts.starters[0], locale: "en", currency: "EUR" }]);
    await waitFor(() => expect(screen.queryByText(texts.writing)).toBeNull());
    expect(screen.queryByRole("button", { name: texts.starters[0] })).toBeNull();
  });

  it("keeps the question and gives the reason when no answer comes", async () => {
    answers["POST /api/v1/assistant/messages"] = [{ status: 429, body: { code: "assistant.limit" } }];
    openWindow();
    const box = (await screen.findByLabelText(texts.write)) as HTMLTextAreaElement;
    await screen.findByText(texts.greeting);
    fireEvent.change(box, { target: { value: "Any phones?" } });
    fireEvent.click(screen.getByRole("button", { name: texts.send }));
    expect(await screen.findByText(texts.errors.limit)).toBeTruthy();
    await waitFor(() => expect(box.value).toBe("Any phones?"));
  });

  it("asks whether it helped and offers a person when it did not", async () => {
    const rated = { ...talk, messages: [talk.messages[0], { ...talk.messages[1], helpful: false }] };
    answers[view] = [{ body: talk }, { body: rated }];
    openWindow();
    const group = await screen.findByRole("group", { name: texts.helpful });
    expect(screen.getAllByRole("link", { name: texts.person })).toHaveLength(1);
    fireEvent.click(within(group).getByRole("button", { name: texts.no }));
    expect(await screen.findByText(texts.thanks)).toBeTruthy();
    expect(sent("PUT /api/v1/assistant/messages/2/rating")).toEqual([{ helpful: false }]);
    expect(screen.getAllByRole("link", { name: texts.person })).toHaveLength(2);
  });

  it("says that it does not know, starts over, and leads to the contact page", async () => {
    answers[view] = [{ body: { ...talk, messages: [talk.messages[0], message(2, false, "", { offerHuman: true })] } }, { body: { ...empty, greeting: "Welcome!" } }];
    openWindow();
    expect(await screen.findByText(texts.unknown)).toBeTruthy();
    expect(screen.getAllByRole("link", { name: texts.person })[0].getAttribute("href")).toBe("/en/contact");
    fireEvent.click(screen.getByRole("button", { name: texts.again }));
    expect(await screen.findByText("Welcome!")).toBeTruthy();
    expect(sent("POST /api/v1/assistant/end")).toHaveLength(1);
  });

  it("waits for an answer that is written for an earlier page", async () => {
    answers[view] = [{ body: { ...talk, writing: true, messages: [talk.messages[0]] } }, { body: talk }];
    openWindow();
    expect(await screen.findByText(texts.writing)).toBeTruthy();
    expect(await screen.findByRole("link", { name: /Orvia 5/ }, { timeout: 4000 })).toBeTruthy();
  });
});

describe("AnswerBody", () => {
  it("writes no HTML of an answer and no foreign links", () => {
    const { container } = render(<AnswerBody text={"<img src=x onerror=alert(1)> **Hi**\n- one"} />);
    expect(container.querySelector("img")).toBeNull();
    expect(container.querySelector("strong")?.textContent).toBe("Hi");
    expect(container.querySelectorAll("li")).toHaveLength(1);
  });
});

describe("AssistantLauncher", () => {
  const launcher = () => render(<AssistantLauncher locale="en" timeZone="UTC" texts={texts} money={money} />);
  afterEach(() => {
    path.now = "/en";
  });

  it("is a link to the contact page without JavaScript and asks nothing until it is pressed", async () => {
    launcher();
    const button = screen.getByRole("button", { name: texts.open });
    expect(button.getAttribute("href")).toBe("/en/contact");
    expect(calls).toHaveLength(0);
    fireEvent.click(button);
    expect(await screen.findByRole("dialog", { name: texts.title })).toBeTruthy();
    expect(await screen.findByText(texts.greeting)).toBeTruthy();
  });

  it("closes with Escape and gives the focus back", async () => {
    launcher();
    const button = screen.getByRole("button", { name: texts.open });
    fireEvent.keyDown(button, { key: " " });
    fireEvent.keyDown(await screen.findByRole("dialog"), { key: "Escape" });
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(document.activeElement).toBe(button);
  });

  it("is not in the admin panel", () => {
    path.now = "/en/admin/orders";
    launcher();
    expect(screen.queryByRole("button")).toBeNull();
  });
});

describe("Composer", () => {
  it("sends with Enter, starts a line with Shift+Enter and never sends an empty text", () => {
    const onSend = vi.fn();
    const box = (value: string) => <Composer labels={{ write: "Write", send: "Send" }} busy={false} value={value} onChange={() => {}} onSend={onSend} maxLength={500} />;
    const { rerender } = render(box("  "));
    fireEvent.keyDown(screen.getByLabelText("Write"), { key: "Enter" });
    rerender(box(" Hi "));
    fireEvent.keyDown(screen.getByLabelText("Write"), { key: "Enter", shiftKey: true });
    expect(onSend).not.toHaveBeenCalled();
    fireEvent.keyDown(screen.getByLabelText("Write"), { key: "Enter" });
    expect(onSend).toHaveBeenCalledExactlyOnceWith("Hi");
  });
});
