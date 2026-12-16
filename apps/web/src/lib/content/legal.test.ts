import { describe, expect, it } from "vitest";
import { legalHref, splitFooterPages } from "./legal";

const pages = [
  { title: "About", slug: "about", legal: null },
  { title: "Datenschutz", slug: "datenschutz", legal: "Privacy" },
  { title: "AGB", slug: "agb", legal: "Terms" },
  { title: "Odd", slug: "odd", legal: "Unknown" },
];

describe("legal pages", () => {
  it("puts the legal pages in role order and leaves the rest", () => {
    const { legal, other } = splitFooterPages(pages);
    expect(legal.map((p) => p.slug)).toEqual(["agb", "datenschutz"]);
    expect(other.map((p) => p.slug)).toEqual(["about", "odd"]);
  });

  it("finds a role's address", () => {
    expect(legalHref("de", pages, "Privacy")).toBe("/de/datenschutz");
    expect(legalHref("fa", [{ title: "قوانین", slug: "قوانین", legal: "Terms" }], "Terms")).toBe(`/fa/${encodeURIComponent("قوانین")}`);
    expect(legalHref("de", pages, "Imprint")).toBeNull();
  });
});
