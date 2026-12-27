/** Stored image sizes (longest side), as the API's MediaUrls.Sizes. */
export const imageSizes = [1200, 600, 300] as const;
export type ImageSize = (typeof imageSizes)[number];

const mediaUrl = /^\/api\/v1\/media\/[0-9a-f]{32}\/(1200|600|300)\.webp$/;

/** The demo shop's own pictures (public/demo), kept in the same sizes under a fixed name. */
const demoPhoto = /^\/demo\/[a-z]+\/[a-z0-9-]+\/(1200|600|300)\.webp$/;

/** Whether an address is an uploaded image (served by the API), as opposed to a demo picture or another address. */
export function isMediaUrl(url: string | null | undefined): url is string {
  return typeof url === "string" && mediaUrl.test(url);
}

/** Whether an address is one of the demo shop's pictures in the web's own files. */
export function isDemoPhoto(url: string | null | undefined): url is string {
  return typeof url === "string" && demoPhoto.test(url);
}

/** Whether an address is a picture of this shop kept in several sizes: uploaded, or the demo's. */
export function isShopImage(url: string | null | undefined): url is string {
  return isMediaUrl(url) || isDemoPhoto(url);
}

/** The address of a shop picture in another size; any other address comes back unchanged. */
export function imageVariant(url: string, size: ImageSize): string {
  return isShopImage(url) ? url.replace(/\/(1200|600|300)\.webp$/, `/${size}.webp`) : url;
}
