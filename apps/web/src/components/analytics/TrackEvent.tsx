"use client";

import { useEffect } from "react";
import { trackEvent, type ShopEvent } from "@/lib/analytics/events";

/** Events already recorded: React's development StrictMode runs an effect twice for the same rendered props. */
const recorded = new WeakSet<ShopEvent>();

/** Records a shop event once when a server-rendered page shows (view_item, view_item_list). Renders nothing. */
export function TrackEvent({ event }: { event: ShopEvent }) {
  // Keyed by the items, so the same page component on another product records again.
  const key = `${event.event}:${event.ecommerce.items.map((i) => i.item_id).join(",")}`;
  useEffect(() => {
    if (recorded.has(event)) return;
    recorded.add(event);
    trackEvent(event);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per page and item list
  }, [key]);
  return null;
}
