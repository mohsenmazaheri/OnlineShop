import type { Metadata } from "next";

/** Site ownership codes for Google Search Console and Bing Webmaster Tools (store settings, public values). */
export type SiteVerification = { google: string | null; bing: string | null };

/** No ownership codes (none set, or the API is unreachable). */
export const noVerification: SiteVerification = { google: null, bing: null };

/** What a code looks like (the API checks the same before saving); anything else is never put into a tag. */
const codePattern = /^[A-Za-z0-9_-]{8,100}$/;

function code(value: unknown): string | null {
  return typeof value === "string" && codePattern.test(value) ? value : null;
}

/** The codes from the API's /store answer, keeping only well-formed ones. */
export function toSiteVerification(value: { google?: string | null; bing?: string | null } | null | undefined): SiteVerification {
  return { google: code(value?.google), bing: code(value?.bing) };
}

/**
 * The meta tags of every storefront page: google-site-verification and msvalidate.01. Their verifiers are HTML-limited
 * bots for Next.js (Google-Site-Verification, Bingbot), so they find the tags in <head>.
 */
export function verificationMetadata(codes: SiteVerification): Metadata["verification"] {
  if (!codes.google && !codes.bing) return undefined;
  return {
    ...(codes.google ? { google: codes.google } : {}),
    ...(codes.bing ? { other: { "msvalidate.01": codes.bing } } : {}),
  };
}

/** The admin form's request (empty = none; the API reduces a pasted meta tag to its code). */
export function verificationRequest(form: FormData): SiteVerification {
  const text = (name: string) => {
    const value = form.get(name);
    return typeof value === "string" && value.trim() ? value.trim() : null;
  };
  return { google: text("google"), bing: text("bing") };
}
