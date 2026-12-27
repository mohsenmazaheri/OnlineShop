"use client";

import Image from "next/image";
import { useEffect, useId, useRef, useState, useSyncExternalStore, type ChangeEvent } from "react";
import { displayMoney } from "@/components/product/Price";
import { Button, buttonClass } from "@/components/ui/Button";
import { Icon } from "@/components/ui/Icon";
import { productPath } from "@/lib/catalog/product-path";
import type { DisplayCurrency } from "@/lib/currency/display";
import { imageVariant } from "@/lib/media/image";
import { imageProblem, searchByImage, shrinkPhoto, type ImageSearchResult } from "@/lib/search/photo";

export type ImageTexts = {
  imageSearch: string;
  imageTitle: string;
  imageHint: string;
  imageChoose: string;
  imageSearching: string;
  imageResults: string;
  imageNothing: string;
  imageBusy: string;
  imageFailed: string;
  imageClose: string;
  imageErrors: Record<string, string>;
};

type Props = {
  locale: string;
  texts: ImageTexts;
  money: DisplayCurrency;
  className?: string;
  /** Sends the photo (tests pass their own). */
  search?: typeof searchByImage;
  /** Shrinks the photo before sending it (tests pass their own). */
  shrink?: (file: File) => Promise<File>;
};

type State =
  | { phase: "idle" }
  | { phase: "searching" }
  | { phase: "found"; products: ImageSearchResult["products"] }
  | { phase: "problem"; message: string };

const subscribeNothing = () => () => {};

/**
 * The photo button of the search box (the shop's imageSearch option): the visitor takes or chooses a photo, the
 * browser shrinks it, and the shop's own server lists the products that look like it (`POST
 * /api/v1/catalog/image-search`). The photo is shown only here and is not stored by the shop. Shown only once the page
 * runs JavaScript.
 */
export function ImageSearch({ locale, texts, money, className = "", search = searchByImage, shrink = shrinkPhoto }: Props) {
  const hydrated = useSyncExternalStore(subscribeNothing, () => true, () => false);
  const titleId = useId();
  const dialog = useRef<HTMLDialogElement>(null);
  const [state, setState] = useState<State>({ phase: "idle" });
  const [preview, setPreview] = useState<string | null>(null);

  useEffect(
    () => () => {
      if (preview) URL.revokeObjectURL(preview);
    },
    [preview],
  );

  function open() {
    setState({ phase: "idle" });
    setPreview(null);
    dialog.current?.showModal();
  }

  async function choose(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0];
    event.target.value = "";
    if (!file) return;
    setPreview(URL.createObjectURL(file));
    setState({ phase: "searching" });
    const result = await search(await shrink(file), locale);
    setState(result.ok ? { phase: "found", products: result.data.products } : { phase: "problem", message: imageProblem(result.problem, texts) });
  }

  const status =
    state.phase === "searching"
      ? texts.imageSearching
      : state.phase === "problem"
        ? state.message
        : state.phase === "found" && state.products.length === 0
          ? texts.imageNothing
          : state.phase === "idle"
            ? texts.imageHint
            : "";

  return (
    <>
      <button
        type="button"
        onClick={open}
        hidden={!hydrated}
        aria-label={texts.imageSearch}
        title={texts.imageSearch}
        className={`flex h-full min-w-11 shrink-0 items-center justify-center text-muted hover:text-foreground ${className}`}
      >
        <Icon name="camera" size={20} />
      </button>
      <dialog
        ref={dialog}
        aria-labelledby={titleId}
        className="m-auto max-h-[90svh] w-[min(32rem,calc(100vw-2rem))] overflow-auto rounded-2xl border border-border bg-surface p-4 text-foreground shadow-lg backdrop:bg-inverse/70"
      >
        <div className="flex items-center justify-between gap-2">
          <h2 id={titleId} className="text-base font-bold">
            {texts.imageTitle}
          </h2>
          <button type="button" onClick={() => dialog.current?.close()} aria-label={texts.imageClose} className="flex h-11 w-11 items-center justify-center rounded-xl hover:bg-surface-muted">
            <Icon name="close" size={20} />
          </button>
        </div>
        {preview && (
          // eslint-disable-next-line @next/next/no-img-element -- the visitor's own photo as a blob: address, nothing to optimize
          <img src={preview} alt="" className="mx-auto mt-3 max-h-40 rounded-xl object-contain" />
        )}
        <p role="status" className={`mt-3 min-h-10 text-sm ${state.phase === "problem" ? "text-danger" : "text-muted"}`}>
          {status}
        </p>
        {state.phase === "found" && state.products.length > 0 && (
          <section aria-labelledby={`${titleId}-results`}>
            <h3 id={`${titleId}-results`} className="text-sm font-bold">
              {texts.imageResults}
            </h3>
            <ul className="mt-2 grid gap-1">
              {state.products.map((p) => (
                <li key={p.number}>
                  <a href={productPath(locale, p.number, p.slug)} className="flex min-h-12 items-center gap-3 rounded-xl p-1 hover:bg-surface-muted">
                    <span className="h-12 w-12 shrink-0 overflow-hidden rounded-lg bg-surface-muted">
                      {p.imageUrl && <Image src={imageVariant(p.imageUrl, 300)} alt="" width={48} height={48} unoptimized className="h-full w-full object-cover" />}
                    </span>
                    <span className="line-clamp-2 flex-1 text-sm">{p.name}</span>
                    <span className="shrink-0 text-xs font-bold">{displayMoney(p.price, money, locale)}</span>
                  </a>
                </li>
              ))}
            </ul>
          </section>
        )}
        <div className="mt-3 flex flex-wrap justify-end gap-2">
          <label className={buttonClass("secondary", "md", "cursor-pointer focus-within:ring-2 focus-within:ring-primary")}>
            <Icon name="camera" size={18} />
            {texts.imageChoose}
            <input type="file" accept="image/*" onChange={choose} disabled={state.phase === "searching"} className="sr-only" />
          </label>
          <Button variant="primary" onClick={() => dialog.current?.close()}>
            {texts.imageClose}
          </Button>
        </div>
      </dialog>
    </>
  );
}
