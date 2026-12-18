/** Helpers of the customer communication pages (10h): list filters, unsubscribe links and order conversations. Pure. */

export const contactStatuses = ["New", "Answered", "Closed"] as const;
export const newsletterStatuses = ["Pending", "Confirmed", "Unsubscribed"] as const;

export type ListFilters<S extends string> = { status: S | ""; q: string };

const first = (value: string | string[] | undefined) => (Array.isArray(value) ? (value[0] ?? "") : (value ?? ""));

/** The status filter, search and page of an admin list from the address; anything malformed is dropped. */
export function readListFilters<S extends string>(
  query: Record<string, string | string[] | undefined>,
  statuses: readonly S[],
): { filters: ListFilters<S>; page: number } {
  const status = first(query.status);
  return {
    filters: { status: (statuses as readonly string[]).includes(status) ? (status as S) : "", q: first(query.q).trim().slice(0, 100) },
    page: Math.min(10_000, Math.max(1, Number.parseInt(first(query.page), 10) || 1)),
  };
}

/** The search part for the API call or a page link: the filters that are set, and the page after the first. */
export function listSearch(filters: ListFilters<string>, page = 1): string {
  const params = new URLSearchParams();
  if (filters.status) params.set("status", filters.status);
  if (filters.q) params.set("q", filters.q);
  if (page > 1) params.set("page", String(page));
  return params.toString();
}

/** Which list an unsubscribe link stops; null for anything else. */
export type UnsubscribeList = "newsletter" | "alerts";

/** The list an unsubscribe link names (newsletter or wishlist alerts), or null for anything else. */
export function unsubscribeList(value: string | string[] | undefined): UnsubscribeList | null {
  const list = first(value);
  return list === "newsletter" || list === "alerts" ? list : null;
}

/** The API endpoint that uses the token of each list's links. */
export function unsubscribeEndpoint(list: UnsubscribeList): "/api/v1/newsletter/unsubscribe" | "/api/v1/alerts/unsubscribe" {
  return list === "newsletter" ? "/api/v1/newsletter/unsubscribe" : "/api/v1/alerts/unsubscribe";
}

/** A token from the address: the signed value only (letters, digits, - and _ as Data Protection writes them). */
export function linkToken(value: string | string[] | undefined): string | null {
  const token = first(value);
  return /^[A-Za-z0-9_-]{20,1024}$/.test(token) ? token : null;
}

type HistoryEntry = { kind: string; text?: string | null; atUtc: string; byStaff: boolean; isInternal: boolean };

const messageKinds = new Set(["CustomerMessage", "StaffMessage"]);

/** Whether a history entry is a message between the customer and the shop (shown as a conversation, not in the history). */
export function isOrderMessage(entry: { kind: string }): boolean {
  return messageKinds.has(entry.kind);
}

/** The order's history split into the conversation (oldest first, erased texts left out) and the other events. */
export function splitHistory<E extends HistoryEntry>(history: readonly E[]): { messages: E[]; events: E[] } {
  const messages = history.filter((e) => isOrderMessage(e) && e.text);
  const events = history.filter((e) => !isOrderMessage(e));
  return { messages, events };
}
