"use client";

import { usePathname } from "next/navigation";
import { useEffect, useRef } from "react";
import { useConsent } from "@/components/consent/CookieBanner";
import type { AnalyticsWindow } from "@/lib/analytics/events";
import { browserStorage, forgetAttribution, rememberTouch, touchFrom, type Touch } from "@/lib/analytics/attribution";
import { documentPath, grantConsent, initConsentMode, loadTags, revokeConsent, trackNavigation } from "@/lib/analytics/loader";
import { sendPageView } from "@/lib/analytics/page-view";
import { hasTags, tagsAllowedOn, type MarketingTags } from "@/lib/analytics/tags";
import { optionalAllowed } from "@/lib/consent/consent";

/** The page's window with the tags' globals (dataLayer, gtag, fbq, _paq). */
const tagWindow = () => window as unknown as AnalyticsWindow;

/**
 * Page counting and the shop's marketing tags. The shop's own counter runs always (no cookies, nothing personal);
 * the tags only where optional tags are allowed: at once in shops that do not ask, else after "accept all", with
 * Consent Mode v2 told about the choice. Navigations inside the shop count as page views too.
 */
export function StoreAnalytics({ tags, consentRequired }: { tags: MarketingTags; consentRequired: boolean }) {
  const pathname = usePathname();
  const choice = useConsent();
  const landed = useRef(false);
  /** The consent state last told to the tags, so a navigation does not repeat it. */
  const applied = useRef<"granted" | "denied" | null>(null);
  /** The landing page's campaign or referring site, kept until the visitor's choice allows storing it. */
  const landingTouch = useRef<{ touch: Touch | null; kept: boolean } | null>(null);
  const allowed = choice !== "server" && optionalAllowed(consentRequired, choice);

  useEffect(() => {
    const landing = !landed.current;
    landed.current = true;
    if (landing) landingTouch.current = { touch: touchFrom(new URL(window.location.href), document.referrer, window.location.hostname), kept: false };
    sendPageView(pathname, document.referrer, landing);
    if (!landing) trackNavigation(tagWindow(), document, window.location.href);
  }, [pathname]);

  // The origin of an order is kept in the browser only where optional storage is allowed (like the tags).
  useEffect(() => {
    const storage = browserStorage();
    if (choice === "server" || !storage) return;
    const landing = landingTouch.current;
    if (allowed) {
      if (landing && !landing.kept) {
        rememberTouch(landing.touch, storage);
        landing.kept = true;
      }
    } else if (choice !== null) {
      forgetAttribution(storage);
    }
  }, [allowed, choice]);

  useEffect(() => {
    if (!hasTags(tags) || choice === "server") return;
    if (!tagsAllowedOn(pathname)) {
      // Tags loaded on a shop page stay in memory across client navigation: leave them behind with a full load.
      if ((tagWindow() as { __osTagsLoaded?: boolean }).__osTagsLoaded) window.location.reload();
      return;
    }
    // A document opened in the panel has the panel's CSP (no tag hosts) until the next full load.
    if (!tagsAllowedOn(documentPath())) return;
    initConsentMode(tagWindow(), consentRequired);
    if (allowed) {
      if (applied.current !== "granted") grantConsent(tagWindow());
      applied.current = "granted";
      loadTags(tagWindow(), document, tags);
    } else if (choice !== null) {
      if (applied.current === "granted") revokeConsent(tagWindow());
      applied.current = "denied";
    }
  }, [tags, consentRequired, choice, allowed, pathname]);

  return null;
}
