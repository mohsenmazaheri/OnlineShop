// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import { ImageSearch } from "./ImageSearch";

const money = { code: "EUR", symbol: null, decimals: 2, roundingStep: 0.01, rate: 1, isBase: true, base: "EUR" };
const photo = new File(["raw"], "IMG_1.jpg", { type: "image/jpeg" });
const small = new File(["small"], "photo.jpg", { type: "image/jpeg" });
const mug = { number: 1042, name: "Blue mug", slug: "blue-mug", imageUrl: "/demo/products/mug.svg", price: 12.5 };

beforeEach(() => {
  // jsdom has no modal dialogs or object URLs.
  HTMLDialogElement.prototype.showModal = function (this: HTMLDialogElement) {
    this.open = true;
  };
  HTMLDialogElement.prototype.close = function (this: HTMLDialogElement) {
    this.open = false;
  };
  URL.createObjectURL = vi.fn(() => "blob:photo");
  URL.revokeObjectURL = vi.fn();
});

afterEach(() => cleanup());

async function chooseWith(search: ReturnType<typeof vi.fn>, shrink = vi.fn(() => Promise.resolve(small))) {
  render(<ImageSearch locale="en" texts={en.header} money={money} search={search as never} shrink={shrink} />);
  await act(async () => {
    fireEvent.click(screen.getByRole("button", { name: en.header.imageSearch }));
  });
  expect(screen.getByRole("status").textContent).toBe(en.header.imageHint);
  const input = document.querySelector<HTMLInputElement>('input[type="file"]')!;
  await act(async () => {
    fireEvent.change(input, { target: { files: [photo] } });
  });
  return shrink;
}

describe("ImageSearch", () => {
  it("sends the shrunk photo and lists the products that look like it", async () => {
    const search = vi.fn(() => Promise.resolve({ ok: true, data: { products: [mug] } }));

    const shrink = await chooseWith(search);

    expect(shrink).toHaveBeenCalledWith(photo);
    expect(search).toHaveBeenCalledWith(small, "en");
    expect(screen.getByRole("heading", { name: en.header.imageResults })).toBeTruthy();
    const link = screen.getByRole("link", { name: /Blue mug/ });
    expect(link.getAttribute("href")).toBe("/en/p/1042/blue-mug");
    expect(link.textContent).toContain("12.50");
    expect(document.querySelector('img[src="blob:photo"]')).toBeTruthy();
  });

  it("says so when nothing looks like the photo", async () => {
    await chooseWith(vi.fn(() => Promise.resolve({ ok: true, data: { products: [] } })));

    expect(screen.getByRole("status").textContent).toBe(en.header.imageNothing);
    expect(screen.queryByRole("link")).toBeNull();
  });

  it("explains a refused photo", async () => {
    await chooseWith(vi.fn(() => Promise.resolve({ ok: false, problem: { status: 400, code: "image_search.invalid", fieldErrors: {} } })));

    expect(screen.getByRole("status").textContent).toBe(en.header.imageErrors.invalid);
  });

  it("shows the searching state while the shop answers", async () => {
    let answer: (value: unknown) => void = () => undefined;
    const search = vi.fn(() => new Promise((resolve) => (answer = resolve)));

    await chooseWith(search);

    expect(screen.getByRole("status").textContent).toBe(en.header.imageSearching);
    expect(document.querySelector<HTMLInputElement>('input[type="file"]')!.disabled).toBe(true);
    await act(async () => answer({ ok: true, data: { products: [mug] } }));
    expect(screen.getByRole("link", { name: /Blue mug/ })).toBeTruthy();
  });
});
