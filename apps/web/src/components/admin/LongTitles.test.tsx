// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import { LongTitles } from "./LongTitles";

const texts = en.admin;

describe("LongTitles", () => {
  it("links each long title to its product's editor with its language and length", () => {
    render(
      <LongTitles
        locale="en"
        texts={texts}
        report={{ limit: 60, total: 3, items: [{ number: 1001, locale: "de", title: "A very long title | Shop", length: 72 }, { number: 1002, locale: "en", title: "Another | Shop", length: 64 }] }}
      />,
    );
    expect(screen.getByRole("link", { name: "A very long title | Shop" }).getAttribute("href")).toBe("/en/admin/products/1001");
    expect(screen.getByText("Deutsch")).toBeTruthy();
    expect(screen.getByText("72 characters")).toBeTruthy();
    // More than shown: says so.
    expect(screen.getByText(/3 product pages have a title longer than 60 characters/).textContent).toContain("The longest 2 are listed.");
  });

  it("says when every title fits", () => {
    render(<LongTitles locale="en" texts={texts} report={{ limit: 60, total: 0, items: [] }} />);
    expect(screen.getByText("Every product page title fits in 60 characters.")).toBeTruthy();
  });
});
