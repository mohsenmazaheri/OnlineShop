import { tagSources, type MarketingTags } from "@/lib/analytics/tags";
import { trustBadgeHosts } from "@/lib/store/trust-badges";

/**
 * Security headers for every page served by the Next.js app.
 *
 * The CSP cannot use nonces: they require dynamic rendering of every page, which rules out the static
 * shells/ISR we rely on for speed and SEO. Inline scripts are therefore allowed ('unsafe-inline'),
 * while everything else is locked to our own origin — no third-party scripts, fonts or CDNs. The only exceptions are
 * the hosts of the shop's consent-gated marketing tags ({@link tagSources}), trust-seal images and the bank pages
 * that take a posted form ({@link paymentFormTargets}).
 */
export type HeaderOptions = {
  /** Development server: allow eval and websockets for hot reload. */
  isDev: boolean;
  /** The public site is served over HTTPS (SITE_URL starts with https://). */
  https: boolean;
  /** The shop's marketing tags: their hosts are allowed (only those of the tags that are set). */
  tags?: MarketingTags;
};

/**
 * Bank payment pages that only take a posted form (Behpardakht Mellat's startpay page): the pay button posts the
 * bank's reference there, so form-action must allow it. Nothing else may receive a form.
 */
export const paymentFormTargets = ["https://bpm.shaparak.ir"];

/** The CSP: everything from the shop itself, plus trust-seal image hosts and the hosts of the shop's marketing tags. */
export function contentSecurityPolicy({ isDev, https, tags }: HeaderOptions): string {
  const tagHosts = tags ? tagSources(tags) : { script: [], connect: [], img: [] };
  const directives: Record<string, string[]> = {
    "default-src": ["'self'"],
    "script-src": ["'self'", "'unsafe-inline'", ...(isDev ? ["'unsafe-eval'"] : []), ...tagHosts.script],
    "style-src": ["'self'", "'unsafe-inline'"],
    // Trust seals only count when their image loads from the issuer (lib/store/trust-badges.ts).
    "img-src": ["'self'", "data:", "blob:", ...trustBadgeHosts.map((host) => `https://${host}`), ...tagHosts.img],
    "font-src": ["'self'"],
    "connect-src": ["'self'", ...(isDev ? ["ws:"] : []), ...tagHosts.connect],
    "media-src": ["'self'"],
    "manifest-src": ["'self'"],
    "worker-src": ["'self'"],
    "object-src": ["'none'"],
    "base-uri": ["'self'"],
    "form-action": ["'self'", ...paymentFormTargets],
    "frame-ancestors": ["'none'"],
  };

  const policy = Object.entries(directives).map(([name, values]) => `${name} ${values.join(" ")}`);
  // On a plain-HTTP site (local Docker test) this would rewrite asset URLs to https:// and break them.
  if (https) policy.push("upgrade-insecure-requests");
  return policy.join("; ");
}

/** Every security header the proxy sets on a response (HSTS only over https). */
export function securityHeaders(options: HeaderOptions): { key: string; value: string }[] {
  const headers = [
    { key: "Content-Security-Policy", value: contentSecurityPolicy(options) },
    { key: "X-Content-Type-Options", value: "nosniff" },
    { key: "X-Frame-Options", value: "DENY" },
    { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
    { key: "Permissions-Policy", value: "camera=(), microphone=(), geolocation=(), payment=(self)" },
    { key: "Cross-Origin-Opener-Policy", value: "same-origin" },
  ];
  if (options.https) {
    headers.push({ key: "Strict-Transport-Security", value: "max-age=31536000; includeSubDomains" });
  }
  return headers;
}
