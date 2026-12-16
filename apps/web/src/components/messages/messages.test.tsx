// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { OrderDetails } from "@/components/orders/OrderDetails";
import { sampleOrder } from "@/components/orders/orders.test";
import { ContactForm } from "./ContactForm";
import { NewsletterForm } from "./NewsletterForm";
import { OrderMessageForm } from "./OrderMessageForm";
import { PreferenceSwitch } from "./PreferenceSwitch";
import { TokenAction } from "./TokenAction";

const fetchMock = vi.fn();
beforeEach(() => {
  fetchMock.mockReset();
  fetchMock.mockImplementation(async () => new Response(null, { status: 202 }));
  router.refresh.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const problem = (status: number, code: string) => new Response(JSON.stringify({ code }), { status, headers: { "Content-Type": "application/problem+json" } });
const sentBody = (call = 0) => JSON.parse(String((fetchMock.mock.calls[call][1] as RequestInit).body)) as Record<string, unknown>;

describe("NewsletterForm", () => {
  it("asks for a confirmation link and says so", async () => {
    render(<NewsletterForm locale="en" texts={en.messages} />);
    fireEvent.change(screen.getByLabelText(en.messages.newsletterEmail), { target: { value: " ali@example.com " } });
    fireEvent.click(screen.getByRole("button", { name: en.messages.newsletterSubmit }));

    expect(await screen.findByText(en.messages.newsletterSent)).toBeTruthy();
    expect(fetchMock.mock.calls[0][0]).toBe("/api/v1/newsletter");
    expect(sentBody()).toEqual({ email: "ali@example.com", locale: "en", source: "footer" });
  });

  it("shows the API's reason when the address is refused", async () => {
    fetchMock.mockResolvedValueOnce(problem(400, "newsletter.email_invalid"));
    render(<NewsletterForm locale="en" texts={en.messages} />);
    fireEvent.click(screen.getByRole("button", { name: en.messages.newsletterSubmit }));
    expect((await screen.findByRole("alert")).textContent).toBe(en.messages.errors.email_invalid);
  });
});

describe("ContactForm", () => {
  it("sends the message with the hidden field and thanks the sender", async () => {
    render(<ContactForm locale="fa" texts={en.messages} name="Ali" email="ali@example.com" />);
    expect((screen.getByLabelText(en.messages.contactEmail) as HTMLInputElement).value).toBe("ali@example.com");
    fireEvent.change(screen.getByLabelText(en.messages.contactSubject), { target: { value: "Delivery" } });
    fireEvent.change(screen.getByLabelText(en.messages.contactBody), { target: { value: "How long does it take?" } });
    fireEvent.click(screen.getByRole("button", { name: en.messages.contactSend }));

    expect(await screen.findByText(en.messages.contactSent)).toBeTruthy();
    expect(fetchMock.mock.calls[0][0]).toBe("/api/v1/contact");
    expect(sentBody()).toEqual({ name: "Ali", email: "ali@example.com", phoneNumber: null, subject: "Delivery", body: "How long does it take?", locale: "fa", website: null });
  });

  it("explains a refusal and keeps what was typed", async () => {
    fetchMock.mockResolvedValueOnce(problem(429, "contact.too_many"));
    render(<ContactForm locale="en" texts={en.messages} />);
    fireEvent.change(screen.getByLabelText(en.messages.contactSubject), { target: { value: "Hello" } });
    fireEvent.click(screen.getByRole("button", { name: en.messages.contactSend }));
    expect((await screen.findByRole("alert")).textContent).toBe(en.messages.errors.too_many_requests);
    expect((screen.getByLabelText(en.messages.contactSubject) as HTMLInputElement).value).toBe("Hello");
  });
});

describe("TokenAction", () => {
  it("does nothing until the button is pressed, then uses the token once", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }));
    render(<TokenAction endpoint="/api/v1/newsletter/confirm" token="abc" button="Confirm" done="Done!" errors={en.messages.errors} />);
    expect(fetchMock).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole("button", { name: "Confirm" }));
    expect(await screen.findByText("Done!")).toBeTruthy();
    expect(sentBody()).toEqual({ token: "abc" });
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("says when the link no longer works", async () => {
    fetchMock.mockResolvedValue(problem(400, "newsletter.link_invalid"));
    render(<TokenAction endpoint="/api/v1/newsletter/unsubscribe" token="abc" button="Stop" done="Done!" errors={en.messages.errors} />);
    fireEvent.click(screen.getByRole("button", { name: "Stop" }));
    expect((await screen.findByRole("alert")).textContent).toBe(en.messages.errors.link_invalid);
  });
});

describe("PreferenceSwitch", () => {
  it("saves the newsletter choice and shows the answer", async () => {
    fetchMock.mockResolvedValue(new Response(JSON.stringify({ email: "a@b.co", emailConfirmed: true, status: "Confirmed" }), { status: 200 }));
    render(<PreferenceSwitch kind="newsletter" label="Newsletter" on={false} locale="de" errors={en.account.errors} />);
    const box = screen.getByLabelText("Newsletter") as HTMLInputElement;
    fireEvent.click(box);

    await waitFor(() => expect(box.checked).toBe(true));
    expect(fetchMock.mock.calls[0][0]).toBe("/api/v1/account/newsletter");
    expect((fetchMock.mock.calls[0][1] as RequestInit).method).toBe("PUT");
    expect(sentBody()).toEqual({ subscribed: true, locale: "de" });
  });

  it("stays off and explains when the email is not confirmed", async () => {
    fetchMock.mockResolvedValue(problem(400, "account.alerts_email_unconfirmed"));
    render(<PreferenceSwitch kind="alerts" label="Alerts" on={false} locale="en" errors={en.account.errors} />);
    const box = screen.getByLabelText("Alerts") as HTMLInputElement;
    fireEvent.click(box);

    expect((await screen.findByRole("alert")).textContent).toBe(en.account.errors.alerts_email_unconfirmed);
    expect(box.checked).toBe(false);
    expect(sentBody()).toEqual({ on: true, locale: "en" });
  });

  it("cannot be switched on while disabled", () => {
    render(<PreferenceSwitch kind="alerts" label="Alerts" on={false} disabled locale="en" errors={en.account.errors} />);
    expect((screen.getByLabelText("Alerts") as HTMLInputElement).disabled).toBe(true);
  });
});

describe("order messages", () => {
  it("posts a message and reloads the order", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }));
    render(<OrderMessageForm endpoint="/api/v1/account/orders/1001/messages" label="Your message" send="Send" errors={en.orders.errors} />);
    fireEvent.change(screen.getByLabelText("Your message"), { target: { value: " Gift wrap, please " } });
    fireEvent.click(screen.getByRole("button", { name: "Send" }));

    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    expect(sentBody()).toEqual({ text: "Gift wrap, please" });
  });

  it("are shown as a conversation and left out of the history", () => {
    const order = sampleOrder({
      history: [
        { atUtc: "2026-12-16T09:00:00Z", kind: "Placed", status: null, text: null, isInternal: false, byStaff: false },
        { atUtc: "2026-12-16T09:05:00Z", kind: "CustomerMessage", status: null, text: "Gift wrap?", isInternal: false, byStaff: false },
        { atUtc: "2026-12-16T09:10:00Z", kind: "StaffMessage", status: null, text: "Sure, free of charge.", isInternal: false, byStaff: true },
      ],
    });
    render(<OrderDetails order={order} locale="en" texts={en.orders} conversation={{ texts: en.messages, form: <p>form here</p> }} />);

    const conversation = screen.getByRole("region", { name: en.messages.orderMessagesTitle });
    expect(conversation.textContent).toContain("Gift wrap?");
    expect(conversation.textContent).toContain(en.messages.orderMessageYou);
    expect(conversation.textContent).toContain(en.messages.orderMessageFromShop);
    expect(conversation.textContent).toContain("form here");
    const history = screen.getByRole("region", { name: en.orders.historyTitle });
    expect(history.textContent).not.toContain("Gift wrap?");
    expect(history.textContent).toContain(en.orders.historyPlaced);
  });

  it("invite the first message when there is none", () => {
    render(<OrderDetails order={sampleOrder({ history: [] })} locale="en" texts={en.orders} staff conversation={{ texts: en.messages }} />);
    expect(screen.getByText(en.messages.orderMessagesEmptyStaff)).toBeTruthy();
  });
});
