import { uploadFile, type ApiResult } from "@/lib/account/client";
import type { Problem } from "@/lib/account/problems";
import type { components } from "@/lib/api/schema";

export type ImageSearchResult = components["schemas"]["ImageSearchResult"];

/** Longest side of the photo that is sent: the model looks at 224 pixels, and a small upload is quick and reveals less. */
export const photoSide = 512;

/** JPEG quality of the shrunk photo. */
const quality = 0.85;

/** Draws a picture into a canvas of the given size and encodes it as JPEG (null when the browser cannot). */
export type Draw = (picture: ImageBitmap, width: number, height: number) => Promise<Blob | null>;

const drawInCanvas: Draw = async (picture, width, height) => {
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  const context = canvas.getContext("2d");
  if (!context) return null;
  context.fillStyle = "#fff";
  context.fillRect(0, 0, width, height);
  context.drawImage(picture, 0, 0, width, height);
  return new Promise((resolve) => canvas.toBlob(resolve, "image/jpeg", quality));
};

/** The size a picture is shrunk to: its longest side at most {@link photoSide}, never enlarged. */
export function shrunkSize(width: number, height: number): { width: number; height: number } {
  const scale = Math.min(1, photoSide / Math.max(width, height, 1));
  return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)) };
}

/**
 * The photo turned upright (the browser applies the camera's orientation) and shrunk to a small JPEG before it leaves
 * the device. A browser that cannot read or draw it sends the original file (the server checks it either way).
 */
export async function shrinkPhoto(file: File, draw: Draw = drawInCanvas): Promise<File> {
  try {
    const picture = await createImageBitmap(file);
    const size = shrunkSize(picture.width, picture.height);
    const blob = await draw(picture, size.width, size.height);
    picture.close?.();
    return blob ? new File([blob], "photo.jpg", { type: "image/jpeg" }) : file;
  } catch {
    return file;
  }
}

/** Sends the photo to the shop's image search (the language decides the products' names). */
export function searchByImage(photo: File, locale: string, upload: typeof uploadFile = uploadFile): Promise<ApiResult<ImageSearchResult>> {
  return upload<ImageSearchResult>(`/api/v1/catalog/image-search?locale=${encodeURIComponent(locale)}`, photo);
}

export type ImageProblemTexts = { imageBusy: string; imageFailed: string; imageErrors: Record<string, string> };

/** The message for a failed search: the API's reason, too many searches, or a general failure. */
export function imageProblem(problem: Problem, texts: ImageProblemTexts): string {
  if (problem.status === 429) return texts.imageBusy;
  const code = problem.code?.startsWith("image_search.") ? problem.code.slice("image_search.".length) : null;
  return (code && texts.imageErrors[code]) || texts.imageFailed;
}
