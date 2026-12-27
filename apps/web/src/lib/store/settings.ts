import { isLocale, supportedLocales, type Locale } from "@/lib/i18n/config";
import { isShopImage } from "@/lib/media/image";
import { toFeatures, type FeatureKey } from "./features";
import { toTrustBadges, type TrustBadge } from "./trust-badges";
import { noTags, toMarketingTags, type MarketingTags } from "@/lib/analytics/tags";
import { noVerification, toSiteVerification, type SiteVerification } from "@/lib/seo/verification";

/** External sign-in providers this web build has buttons for (slugs from the API). */
export const externalProviders = ["google", "facebook", "microsoft"] as const;

/**
 * Store settings as the web app uses them. The API is the single source of truth (Store section of its
 * configuration); the same Docker image serves every shop because these are read at request time.
 */
export type StoreSettings = {
  name: string;
  defaultLocale: Locale;
  locales: Locale[];
  /** Base currency of every price (ISO 4217, e.g. IRR, EUR). */
  currency: string;
  /** Sign-up methods offered (phone only when an SMS provider is configured). */
  signUp: { email: boolean; phone: boolean };
  /** Sign-in methods offered (SMS codes only when an SMS provider is configured). */
  signIn: { password: boolean; phoneCode: boolean; external: string[] };
  /** Guest checkout, and the countries addresses may be in (ISO codes, upper case). */
  checkout: { guest: boolean; shippingCountries: string[] };
  /** The shop's look, applied at runtime (see lib/branding/style.ts). */
  branding: Branding;
  /** Contact details the admin entered (each null when not set). */
  contact: StoreContact;
  /** IANA time zone of the shop's days, or null (UTC). */
  timeZone: string | null;
  /** Ask visitors before optional cookies and tags (lib/consent/consent.ts). */
  cookieConsent: boolean;
  /** Trust seals for the footer (issuers' hosts only). */
  trustBadges: TrustBadge[];
  /** Marketing tags, loaded after consent (lib/analytics). */
  tags: MarketingTags;
  /** Search Console and Bing codes for every page's meta tags (lib/seo/verification.ts). */
  verification: SiteVerification;
  /** Optional features that are on (lib/store/features.ts). */
  features: FeatureKey[];
};

export type StoreContact = { email: string | null; phone: string | null; address: string | null };

const noContact: StoreContact = { email: null, phone: null, address: null };

export type Branding = {
  primaryColor: string;
  corners: "Sharp" | "Soft" | "Round";
  font: "Vazirmatn" | "System";
  homeLayout: "Classic" | "Catalog" | "Showcase";
  /** Uploaded logo and home banner image (media addresses only), or null. */
  logoUrl: string | null;
  heroImageUrl: string | null;
};

/** The look before the admin changes anything, also used when the API is unreachable. */
export const defaultBranding: Branding = { primaryColor: "#0f766e", corners: "Soft", font: "Vazirmatn", homeLayout: "Classic", logoUrl: null, heroImageUrl: null };

/** Validates API branding: anything unknown falls back to the default (the colour ends up in CSS, so it must be #rrggbb). */
export function toBranding(value: Partial<Record<keyof Branding, unknown>> | null | undefined): Branding {
  const pick = <T extends string>(v: unknown, allowed: readonly T[], fallback: T): T => (allowed.includes(v as T) ? (v as T) : fallback);
  return {
    primaryColor: typeof value?.primaryColor === "string" && /^#[0-9a-f]{6}$/i.test(value.primaryColor) ? value.primaryColor.toLowerCase() : defaultBranding.primaryColor,
    corners: pick(value?.corners, ["Sharp", "Soft", "Round"] as const, defaultBranding.corners),
    font: pick(value?.font, ["Vazirmatn", "System"] as const, defaultBranding.font),
    homeLayout: pick(value?.homeLayout, ["Classic", "Catalog", "Showcase"] as const, defaultBranding.homeLayout),
    // Only the API's own media addresses: nothing else is ever put into an <img>.
    logoUrl: isShopImage(value?.logoUrl as string) ? (value!.logoUrl as string) : null,
    heroImageUrl: isShopImage(value?.heroImageUrl as string) ? (value!.heroImageUrl as string) : null,
  };
}

export type StoreInfoLike = {
  name?: string | null;
  defaultLocale?: string | null;
  locales?: readonly string[] | null;
  currency?: string | null;
  branding?: Partial<Record<keyof Branding, unknown>> | null;
  signUp?: { email?: boolean | null; phone?: boolean | null } | null;
  signIn?: { password?: boolean | null; phoneCode?: boolean | null; external?: readonly string[] | null } | null;
  checkout?: { guest?: boolean | null; shippingCountries?: readonly string[] | null } | null;
  contact?: { email?: string | null; phone?: string | null; address?: string | null } | null;
  timeZone?: string | null;
  cookieConsent?: boolean | null;
  trustBadges?: readonly { name?: string | null; linkUrl?: string | null; imageUrl?: string | null }[] | null;
  tags?: { [K in keyof MarketingTags]?: string | null } | null;
  verification?: { google?: string | null; bing?: string | null } | null;
  features?: readonly unknown[] | null;
};

/** Used when the API cannot be reached, so pages and redirects still work. */
export const fallbackStore: StoreSettings = {
  name: "Online Shop",
  defaultLocale: "fa",
  locales: [...supportedLocales],
  currency: "IRR",
  signUp: { email: true, phone: false },
  signIn: { password: true, phoneCode: false, external: [] },
  checkout: { guest: true, shippingCountries: [] },
  branding: defaultBranding,
  contact: noContact,
  timeZone: null,
  cookieConsent: false,
  trustBadges: [],
  tags: noTags,
  verification: noVerification,
  features: [],
};

/** Validates API data: drops locales this web build cannot render and keeps the default among the locales. */
export function toStoreSettings(info: StoreInfoLike | null | undefined): StoreSettings {
  if (!info) return fallbackStore;

  const name = info.name?.trim() || fallbackStore.name;
  const currency = /^[A-Z]{3}$/.test(info.currency ?? "") ? info.currency! : fallbackStore.currency;
  const signUp = { email: info.signUp?.email ?? true, phone: info.signUp?.phone ?? false };
  const signIn = {
    password: info.signIn?.password ?? true,
    phoneCode: info.signIn?.phoneCode ?? false,
    external: (info.signIn?.external ?? []).filter((p) => (externalProviders as readonly string[]).includes(p)),
  };

  const checkout = {
    guest: info.checkout?.guest ?? true,
    shippingCountries: [...new Set((info.checkout?.shippingCountries ?? []).filter((c) => /^[A-Z]{2}$/.test(c)))],
  };

  const contact = toContact(info.contact);
  const timeZone = isTimeZone(info.timeZone) ? info.timeZone : null;
  const cookieConsent = info.cookieConsent === true;
  const trustBadges = toTrustBadges(info.trustBadges);
  const tags = toMarketingTags(info.tags);
  const verification = toSiteVerification(info.verification);
  const features = toFeatures(info.features);

  const locales = [...new Set((info.locales ?? []).filter(isLocale))];
  if (locales.length === 0) return { ...fallbackStore, name, currency, signUp, signIn, checkout, branding: toBranding(info.branding), contact, timeZone, cookieConsent, trustBadges, tags, verification, features };

  const defaultLocale = isLocale(info.defaultLocale) && locales.includes(info.defaultLocale) ? info.defaultLocale : locales[0];
  return { name, defaultLocale, locales, currency, signUp, signIn, checkout, branding: toBranding(info.branding), contact, timeZone, cookieConsent, trustBadges, tags, verification, features };
}

/**
 * Contact details as links can use them: an email that looks like one (it goes into mailto:), a phone number of digits
 * and separators (tel:), and the address as plain text. Anything else is dropped.
 */
export function toContact(value: { email?: string | null; phone?: string | null; address?: string | null } | null | undefined): StoreContact {
  const email = value?.email?.trim() ?? "";
  const phone = value?.phone?.trim() ?? "";
  const address = value?.address?.trim() ?? "";
  return {
    email: /^[^@\s"<>]+@[^@\s"<>]+\.[^@\s"<>]+$/.test(email) ? email : null,
    phone: /^\+?[0-9][0-9 ()-]{2,30}$/.test(phone) ? phone : null,
    address: address || null,
  };
}

/** The phone number as a tel: address (digits and a leading +). */
export function telHref(phone: string): string {
  return `tel:${phone.replace(/[^0-9+]/g, "")}`;
}

/** A time zone this runtime knows (an IANA id such as Asia/Tehran). */
export function isTimeZone(value: unknown): value is string {
  if (typeof value !== "string" || value.length === 0 || value.length > 64) return false;
  try {
    new Intl.DateTimeFormat("en", { timeZone: value });
    return true;
  } catch {
    return false;
  }
}
