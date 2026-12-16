import { notFound } from "next/navigation";

/**
 * Where the proxy rewrites unknown addresses (lib/seo/missing.ts). notFound() runs before anything streams, so the
 * answer is a real 404 with noindex (a streamed page could only say 200). Next serves it as a shell that the browser
 * fills with [locale]/not-found.tsx inside the layout.
 */
export default function Missing(): never {
  notFound();
}
