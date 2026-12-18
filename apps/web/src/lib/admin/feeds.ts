import type { components } from "@/lib/api/schema";

export type FeedView = components["schemas"]["FeedView"];
export type FeedAddress = components["schemas"]["FeedAddress"];

/** The feeds the shop knows, in the API's order (texts per key in every dictionary under admin.feedHints). */
export const feedKeys = ["google", "meta", "torob", "emalls"] as const;
export type FeedKey = (typeof feedKeys)[number];

/** True for a feed key the admin page knows. */
export function isFeedKey(key: string): key is FeedKey {
  return (feedKeys as readonly string[]).includes(key);
}

/** The body of PUT /admin/feeds: the feeds whose box is not ticked. */
export function feedsRequest(feeds: readonly FeedView[], form: FormData): { off: string[] } {
  return { off: feeds.filter((f) => form.get(`feed-${f.key}`) !== "on").map((f) => f.key) };
}

/** A feed's state for its badge: off by the admin, on but not servable by this shop, or on. */
export function feedState(feed: FeedView): "on" | "off" | "unavailable" {
  if (!feed.on) return "off";
  return feed.available ? "on" : "unavailable";
}

/** File addresses grouped by language, in the order the API lists them (each language with every currency). */
export function addressesByLocale(addresses: readonly FeedAddress[]): { locale: string; addresses: FeedAddress[] }[] {
  const groups: { locale: string; addresses: FeedAddress[] }[] = [];
  for (const address of addresses) {
    const locale = address.locale ?? "";
    const group = groups.find((g) => g.locale === locale);
    if (group) group.addresses.push(address);
    else groups.push({ locale, addresses: [address] });
  }
  return groups;
}
