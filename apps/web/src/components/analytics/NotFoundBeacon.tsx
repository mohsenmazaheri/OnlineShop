"use client";

import { useEffect } from "react";
import { sendNotFound } from "@/lib/analytics/page-view";

/** Addresses already reported by this page (StrictMode runs an effect twice in development). */
const reported = new Set<string>();

/** Tells the shop's 404 report that this address was not found, once per address and page load. Renders nothing. */
export function NotFoundBeacon() {
  useEffect(() => {
    const path = window.location.pathname;
    if (reported.has(path)) return;
    reported.add(path);
    sendNotFound(path, document.referrer);
  }, []);
  return null;
}
