import { readdirSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it, vi } from "vitest";
import { answerPath, listingPage, appRoutes, createPathStatusCache, lookupRoutes, pathCheck, type PathLookups } from "./missing";

describe("pathCheck", () => {
  it("lists every folder of app/[locale] as served by the app or looked up", () => {
    const folders = readdirSync(join(__dirname, "../../app/[locale]"), { withFileTypes: true })
      .filter((entry) => entry.isDirectory() && !entry.name.startsWith("["))
      .map((entry) => entry.name)
      .sort();
    expect([...appRoutes, ...lookupRoutes].sort()).toEqual(folders);
  });

  it("leaves the home page, the app's own routes and non-storefront paths alone", () => {
    for (const path of ["/fa", "/fa/", "/en/search", "/fa/account/orders", "/fa/admin/x/y", "/fa/blog", "/fa/missing", "/api/v1/store", "/sitemap.xml", "/zz/x"]) {
      expect(pathCheck(path), path).toEqual({ kind: "none" });
    }
  });

  it("asks the API about catalogue, landing, blog and content addresses (decoded)", () => {
    expect(pathCheck("/fa/c/%DA%AF%D9%88%D8%B4%DB%8C")).toEqual({ kind: "ask", locale: "fa", path: "c/گوشی" });
    expect(pathCheck("/en/c/electronics/phones")).toEqual({ kind: "ask", locale: "en", path: "c/electronics/phones" });
    expect(pathCheck("/de/b/orvia")).toEqual({ kind: "ask", locale: "de", path: "b/orvia" });
    expect(pathCheck("/fa/l/offers")).toEqual({ kind: "ask", locale: "fa", path: "l/offers" });
    expect(pathCheck("/fa/blog/news")).toEqual({ kind: "ask", locale: "fa", path: "blog/news" });
    expect(pathCheck("/fa/about")).toEqual({ kind: "ask", locale: "fa", path: "about" });
  });

  it("knows at once that no route serves deeper or broken addresses", () => {
    for (const path of ["/fa/a/b", "/fa/c", "/fa/c/a/b/c", "/fa/b", "/fa/b/a/b", "/fa/l/a/b", "/fa/blog/a/b", "/fa/p/abc", "/fa/p", "/fa/%E0%A4%A"]) {
      expect(pathCheck(path), path).toEqual({ kind: "missing", locale: "fa" });
    }
  });

  it("hands product addresses to the slug lookup", () => {
    expect(pathCheck("/fa/p/1001/x")).toEqual({ kind: "product", locale: "fa", parts: { locale: "fa", number: 1001, slug: "x" } });
  });
});

describe("answerPath", () => {
  const lookups = (exists: boolean | null, slug: string | false | null): PathLookups => ({
    exists: vi.fn(async () => exists),
    productSlug: vi.fn(async () => slug),
  });

  it("rewrites what does not exist to the 404 route of its language", async () => {
    expect(await answerPath("/en/c/nothing", "", lookups(false, null))).toEqual({ kind: "missing", rewrite: "/en/missing" });
    expect(await answerPath("/fa/p/999", "", lookups(null, false))).toEqual({ kind: "missing", rewrite: "/fa/missing" });
    expect(await answerPath("/fa/x/y", "", lookups(true, "x"))).toEqual({ kind: "missing", rewrite: "/fa/missing" });
  });

  it("renders the page when it exists or the API cannot tell", async () => {
    expect(await answerPath("/en/c/phones", "", lookups(true, null))).toEqual({ kind: "page" });
    expect(await answerPath("/en/c/phones", "", lookups(null, null))).toEqual({ kind: "page" });
    expect(await answerPath("/fa/p/1001/x", "", lookups(null, null))).toEqual({ kind: "page" });
    expect(await answerPath("/fa/p/1001/x", "", lookups(null, "x"))).toEqual({ kind: "page" });
  });

  it("redirects an old product slug, keeping the query", async () => {
    expect(await answerPath("/en/p/1001/old", "?sku=A", lookups(null, "new"))).toEqual({ kind: "redirect", location: "/en/p/1001/new?sku=A" });
  });

  it("asks nothing for the app's own routes", async () => {
    const quiet = lookups(false, false);
    expect(await answerPath("/fa/cart", "", quiet)).toEqual({ kind: "page" });
    expect(quiet.exists).not.toHaveBeenCalled();
    expect(quiet.productSlug).not.toHaveBeenCalled();
  });
});

describe("listingPage", () => {
  it("reads a listing's page from 2 on", () => {
    expect(listingPage("c/phones", "?page=3")).toBe(3);
    expect(listingPage("b/orvia", "?sort=new&page=2")).toBe(2);
    expect(listingPage("l/offers", "?page=02")).toBe(2);
  });

  it("ignores the first page, odd values and other addresses", () => {
    for (const search of ["", "?page=1", "?page=0", "?page=-2", "?page=x", "?page=2.5", "?page=9999999"]) expect(listingPage("c/phones", search)).toBeNull();
    expect(listingPage("blog/news", "?page=2")).toBeNull();
    expect(listingPage("about", "?page=2")).toBeNull();
  });
});

describe("answerPath with a listing page", () => {
  it("asks whether the listing reaches the page", async () => {
    const exists = vi.fn(async (_path: string, page: number | null) => page === null || page < 3);
    const lookups: PathLookups = { exists, productSlug: async () => null };
    expect(await answerPath("/en/c/phones", "?page=2", lookups)).toEqual({ kind: "page" });
    expect(await answerPath("/en/c/phones", "?page=3", lookups)).toEqual({ kind: "missing", rewrite: "/en/missing" });
    expect(exists).toHaveBeenLastCalledWith("c/phones", 3);
  });
});

describe("createPathStatusCache", () => {
  it("asks the API and remembers only addresses that exist, for a minute", async () => {
    let clock = 0;
    let answer = true;
    const fetchImpl = vi.fn(async () => Response.json({ exists: answer }));
    const exists = createPathStatusCache(() => "http://api", fetchImpl as unknown as typeof fetch, () => clock);

    expect(await exists("c/گوشی")).toBe(true);
    expect(fetchImpl).toHaveBeenCalledWith(`http://api/api/v1/catalog/path-status?path=${encodeURIComponent("c/گوشی")}`, expect.anything());
    answer = false;
    expect(await exists("c/گوشی")).toBe(true);
    expect(fetchImpl).toHaveBeenCalledTimes(1);
    clock = 60_001;
    expect(await exists("c/گوشی")).toBe(false);
    expect(await exists("c/گوشی")).toBe(false);
    expect(fetchImpl).toHaveBeenCalledTimes(3);
  });

  it("asks for a listing page and remembers it apart from the first page", async () => {
    const fetchImpl = vi.fn<(url: string, init: RequestInit) => Promise<Response>>(async (url) => Response.json({ exists: !url.includes("page=") }));
    const exists = createPathStatusCache(() => "http://api", fetchImpl as unknown as typeof fetch);
    expect(await exists("c/phones")).toBe(true);
    expect(await exists("c/phones", null, 4)).toBe(false);
    expect(fetchImpl.mock.calls[1][0]).toBe("http://api/api/v1/catalog/path-status?path=c%2Fphones&page=4");
  });

  it("passes the visitor's address on", async () => {
    const fetchImpl = vi.fn<(url: string, init: RequestInit) => Promise<Response>>(async () => Response.json({ exists: false }));
    await createPathStatusCache(() => "http://api", fetchImpl as unknown as typeof fetch)("about", "203.0.113.7");
    expect(fetchImpl.mock.calls[0][1].headers).toEqual({ Accept: "application/json", "X-Forwarded-For": "203.0.113.7" });
  });

  it("answers null when the API cannot tell", async () => {
    const failing = createPathStatusCache(() => "http://api", (async () => new Response(null, { status: 503 })) as unknown as typeof fetch);
    const odd = createPathStatusCache(() => "http://api", (async () => Response.json({})) as unknown as typeof fetch);
    const down = createPathStatusCache(() => "http://api", (async () => {
      throw new Error("ECONNREFUSED");
    }) as unknown as typeof fetch);

    expect(await failing("about")).toBeNull();
    expect(await odd("about")).toBeNull();
    expect(await down("about")).toBeNull();
  });
});
