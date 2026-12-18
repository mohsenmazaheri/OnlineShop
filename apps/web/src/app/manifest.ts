import type { MetadataRoute } from "next";
import { buildManifest } from "@/lib/pwa/manifest";
import { loadStore } from "@/lib/store/load";

/** The web app manifest, built per request from the store's name and settings (nothing shop-specific at build time). */
export default async function manifest(): Promise<MetadataRoute.Manifest> {
  return buildManifest(await loadStore());
}
