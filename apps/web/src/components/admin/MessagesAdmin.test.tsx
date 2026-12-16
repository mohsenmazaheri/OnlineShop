// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { ContactDetail, ContactPage, SubscriberPage } from "@/lib/account/session";
import en from "@/lib/i18n/dictionaries/en.json";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { ContactInbox, ContactMessageView, ListFilterForm, SubscriberList } from "./MessagesAdmin";

const fetchMock = vi.fn();
beforeEach(() => {
  fetchMock.mockReset();
  fetchMock.mockImplementation(async () => new Response(JSON.stringify({}), { status: 200 }));
  router.refresh.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const id = "0193f2a0-0000-7000-8000-000000000001";
const noFilters = { status: "" as const, q: "" };

const inbox: ContactPage = {
  items: [{ id, number: 7, name: "Sara", email: "sara@example.com", subject: "Delivery time", status: "New", createdUtc: "2026-12-16T09:00:00Z", replies: 0 }],
  total: 60,
  page: 1,
  pageSize: 50,
  newCount: 1,
};

const message: ContactDetail = {
  id,
  number: 7,
  name: "Sara",
  email: "sara@example.com",
  phoneNumber: "+37491000000",
  subject: "Delivery time",
  body: "How long?",
  locale: "en",
  status: "Answered",
  createdUtc: "2026-12-16T09:00:00Z",
  fromCustomer: true,
  replies: [{ body: "Two days.", sentUtc: "2026-12-16T10:00:00Z", staffName: null }],
};

describe("contact inbox", () => {
  it("links each message and pages on", () => {
    render(<ContactInbox locale="en" texts={en.messages} page={inbox} filters={{ status: "New", q: "sara" }} />);
    expect(screen.getByRole("link", { name: /Delivery time/ }).getAttribute("href")).toBe(`/en/admin/messages/${id}`);
    expect(screen.getByRole("link", { name: en.messages.admin.older }).getAttribute("href")).toBe("/en/admin/messages?status=New&q=sara&page=2");
  });

  it("says when there is nothing", () => {
    render(<ContactInbox locale="en" texts={en.messages} page={{ ...inbox, items: [], total: 0 }} filters={noFilters} />);
    expect(screen.getByText(en.messages.admin.inboxEmpty)).toBeTruthy();
  });

  it("filters with a plain GET form", () => {
    const { container } = render(
      <ListFilterForm statuses={["New", "Closed"]} labels={en.messages.admin.statuses} filters={{ status: "Closed", q: "x" }} all="All" search="Search" show="Show" />,
    );
    const form = container.querySelector("form")!;
    expect(form.getAttribute("method")).toBe("get");
    expect((screen.getByLabelText("Show") as HTMLSelectElement).value).toBe("Closed");
  });
});

describe("one contact message", () => {
  it("shows the question and answers, and sends a reply for staff who may", async () => {
    render(<ContactMessageView locale="en" texts={en.messages} message={message} canManage />);
    expect(screen.getByText("How long?")).toBeTruthy();
    expect(screen.getByText("Two days.")).toBeTruthy();
    expect(screen.getByText(en.messages.admin.inboxCustomer)).toBeTruthy();

    fireEvent.change(screen.getByLabelText(en.messages.admin.inboxReplyLabel.replace("{email}", "sara@example.com")), { target: { value: "Three days." } });
    fireEvent.click(screen.getByRole("button", { name: en.messages.admin.inboxReplySend }));
    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    expect(fetchMock.mock.calls[0][0]).toBe(`/api/v1/admin/messages/${id}/reply`);
    expect(JSON.parse(String((fetchMock.mock.calls[0][1] as RequestInit).body))).toEqual({ body: "Three days." });

    fireEvent.click(screen.getByRole("button", { name: en.messages.admin.inboxClose }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
    expect(fetchMock.mock.calls[1][0]).toBe(`/api/v1/admin/messages/${id}/status`);
    expect((fetchMock.mock.calls[1][1] as RequestInit).method).toBe("PUT");
  });

  it("is read-only without customers.manage", () => {
    render(<ContactMessageView locale="en" texts={en.messages} message={message} canManage={false} />);
    expect(screen.queryByRole("button")).toBeNull();
  });
});

describe("newsletter addresses", () => {
  const page: SubscriberPage = {
    items: [
      { id, email: "ali@example.com", locale: "fa", status: "Confirmed", source: "footer", createdUtc: "2026-12-01T09:00:00Z", confirmedUtc: "2026-12-01T10:00:00Z", unsubscribedUtc: null },
    ],
    total: 1,
    page: 1,
    pageSize: 50,
    counts: { pending: 2, confirmed: 1, unsubscribed: 3 },
  };

  it("lists them with counts and deletes after a confirmation", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }));
    vi.stubGlobal("confirm", () => true);
    render(<SubscriberList locale="en" texts={en.messages} page={page} filters={noFilters} canManage languageNames={{ fa: "فارسی" }} />);

    expect(screen.getByText("1 confirmed · 2 waiting · 3 left")).toBeTruthy();
    expect(screen.getByText("فارسی")).toBeTruthy();
    expect(screen.getByText(en.messages.admin.newsletterStatuses.Confirmed)).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: en.messages.admin.newsletterDelete }));
    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    expect(fetchMock.mock.calls[0][0]).toBe(`/api/v1/admin/newsletter/${id}`);
    expect((fetchMock.mock.calls[0][1] as RequestInit).method).toBe("DELETE");
  });

  it("keeps the address when the confirmation is declined", () => {
    vi.stubGlobal("confirm", () => false);
    render(<SubscriberList locale="en" texts={en.messages} page={page} filters={noFilters} canManage languageNames={{}} />);
    fireEvent.click(screen.getByRole("button", { name: en.messages.admin.newsletterDelete }));
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
