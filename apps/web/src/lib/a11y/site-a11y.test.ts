/**
 * Accessibility audit of a running shop (phase 11e, WCAG 2.2 AA): axe in a real browser on every kind of storefront
 * page (fa = RTL and en) and every admin section (signed in as the demo admin), in the light and the dark theme, plus
 * keyboard checks (skip link, visible focus, no trap). Runs only with A11Y_AUDIT_URL (a production build with the
 * demo catalogue, as in the CI lighthouse job); uses an installed Chrome (A11Y_BROWSER: chrome, msedge, …), no download.
 *
 *   A11Y_AUDIT_URL=http://localhost:3000 npx vitest run src/lib/a11y/site-a11y.test.ts --silent=false
 *
 * A11Y_DETAILS=1 prints every failing element. The admin signs in with A11Y_ADMIN_EMAIL/A11Y_ADMIN_PASSWORD, else the development demo admin of
 * src/OnlineShop.Api/appsettings.Development.json (DemoUsers).
 */
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import AxeBuilder from "@axe-core/playwright";
import { chromium, type Browser, type BrowserContext, type Page } from "playwright-core";
import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { accountPaths, adminPaths, details, storefrontPaths, summarize, views, wcagTags, type FoundPages, type PageResult, type View } from "./audit";

const base = process.env.A11Y_AUDIT_URL?.replace(/\/$/, "");
const minutes = 60_000;

type SitemapEntry = { links: { locale: string; path: string }[] };

async function firstOf(kind: string, locale: string): Promise<string | null> {
  const response = await fetch(`${base}/api/v1/catalog/sitemap/${kind}`);
  if (!response.ok) return null;
  const entries = (await response.json()) as SitemapEntry[];
  return entries.flatMap((e) => e.links).find((l) => l.locale === locale)?.path ?? null;
}

async function found(locale: string): Promise<FoundPages> {
  const [category, product, brand, landing, post, page] = await Promise.all(
    ["Categories", "Products", "Brands", "Landing", "Posts", "Pages"].map((kind) => firstOf(kind, locale)),
  );
  return { category, product, brand, landing, post, page };
}

function adminSignIn(): { identifier: string; password: string } {
  if (process.env.A11Y_ADMIN_EMAIL && process.env.A11Y_ADMIN_PASSWORD)
    return { identifier: process.env.A11Y_ADMIN_EMAIL, password: process.env.A11Y_ADMIN_PASSWORD };
  const settings = JSON.parse(readFileSync(resolve(process.cwd(), "../../src/OnlineShop.Api/appsettings.Development.json"), "utf8")) as {
    DemoUsers: { AdminEmail: string; Password: string };
  };
  return { identifier: settings.DemoUsers.AdminEmail, password: settings.DemoUsers.Password };
}

async function newContext(browser: Browser, view: View): Promise<BrowserContext> {
  const context = await browser.newContext({
    colorScheme: view.theme,
    viewport: { width: view.width, height: view.height },
    isMobile: view.mobile,
    hasTouch: view.mobile,
  });
  // The shop's own theme switch (lib/theme.ts) wins over the system setting.
  await context.addInitScript((value) => window.localStorage.setItem("theme", value), view.theme);
  return context;
}

async function audit(page: Page, url: string, view: View): Promise<PageResult> {
  const response = await page.goto(`${base}${url}`, { waitUntil: "networkidle" });
  const expected = url.includes("no-such-page") ? 404 : 200;
  if (response?.status() !== expected) throw new Error(`${url}: status ${response?.status()}, expected ${expected}`);
  const { violations } = await new AxeBuilder({ page }).withTags([...wcagTags]).analyze();
  return { url, view: view.label, violations };
}

describe.skipIf(!base)("Accessibility audit of a running shop", () => {
  let browser: Browser;
  const storefront: PageResult[] = [];
  const signedIn: PageResult[] = [];
  const opened: PageResult[] = [];

  beforeAll(async () => {
    browser = await chromium.launch({ channel: process.env.A11Y_BROWSER || "chrome" });
  }, minutes);

  // The report first: closing a browser that ran for minutes can be slow.
  afterAll(async () => {
    const results = [...storefront, ...signedIn, ...opened];
    const lines = summarize(results);
    console.log(`Accessibility audit of ${base}: ${new Set(results.map((r) => r.url)).size} pages × ${views.length} views, ${lines.length} rules violated`);
    for (const line of lines) console.log(`  ${line}`);
    if (process.env.A11Y_DETAILS) for (const line of details(results)) console.log(`    ${line}`);
    await browser?.close();
  }, minutes);

  it(
    "storefront pages meet WCAG 2.2 AA in both themes and on a phone",
    async () => {
      const paths = [...storefrontPaths("fa", await found("fa")), ...storefrontPaths("en", await found("en")).slice(0, 3)];
      for (const view of views) {
        const context = await newContext(browser, view);
        const page = await context.newPage();
        for (const path of paths) storefront.push(await audit(page, path, view));
        await context.close();
      }
      expect(summarize(storefront)).toEqual([]);
    },
    30 * minutes,
  );

  it(
    "signed-in and admin pages meet WCAG 2.2 AA in both themes and on a phone",
    async () => {
      const product = Number((await found("fa")).product?.split("/")[1]) || null;
      for (const view of views) {
        const context = await newContext(browser, view);
        const signIn = await context.request.post(`${base}/api/v1/account/login`, {
          data: { ...adminSignIn(), rememberMe: false },
          headers: { Origin: base! },
        });
        expect(signIn.status(), "the demo admin signs in").toBeLessThan(300);
        const orders = await context.request.get(`${base}/api/v1/admin/orders`);
        const order = ((await orders.json()) as { items: { number: number }[] }).items[0]?.number ?? null;
        const page = await context.newPage();
        for (const path of [...accountPaths("fa", order), ...adminPaths("fa", product)]) signedIn.push(await audit(page, path, view));
        await context.close();
      }
      expect(summarize(signedIn)).toEqual([]);
    },
    30 * minutes,
  );

  it(
    "opened menus, search suggestions and a filled cart and checkout meet WCAG 2.2 AA",
    async () => {
      const { product } = await found("fa");
      for (const view of views) {
        const context = await newContext(browser, view);
        const page = await context.newPage();
        const scan = async (label: string) =>
          opened.push({ url: label, view: view.label, violations: (await new AxeBuilder({ page }).withTags([...wcagTags]).analyze()).violations });

        await page.goto(`${base}/fa`, { waitUntil: "networkidle" });
        await page.evaluate(() => document.querySelectorAll("header details").forEach((d) => ((d as HTMLDetailsElement).open = true)));
        await scan("/fa (header menus open)");

        // The product's first slug word brings up suggestions (products, categories, brands).
        const word = product ? decodeURIComponent(product.split("/")[2] ?? "").split("-")[0] : "";
        if (word) {
          await page.goto(`${base}/fa`, { waitUntil: "networkidle" });
          const box = page.getByRole("combobox").first();
          await box.fill(word);
          await page.getByRole("listbox").first().waitFor({ state: "visible", timeout: 10_000 });
          await box.press("ArrowDown");
          await scan(`/fa (suggestions for "${word}")`);
        }

        if (product) {
          const added = await context.request.post(`${base}/api/v1/cart/items?locale=fa`, {
            data: { number: Number(product.split("/")[1]), variantSku: null, quantity: 1 },
            headers: { Origin: base! },
          });
          expect(added.status(), "a product goes into the cart").toBeLessThan(300);
          for (const path of ["/fa/cart", "/fa/checkout"]) {
            await page.goto(`${base}${path}`, { waitUntil: "networkidle" });
            await scan(`${path} (with an item)`);
          }
        }
        await context.close();
      }
      expect(summarize(opened)).toEqual([]);
    },
    15 * minutes,
  );

  it(
    "can be used with the keyboard: a skip link first, focus always visible, no trap",
    async () => {
      const context = await newContext(browser, views[0]);
      const page = await context.newPage();
      const problems: string[] = [];
      const { product } = await found("fa");
      for (const path of ["/fa", "/en", ...(product ? [`/fa/${product}`] : []), "/fa/account/login"]) {
        await page.goto(`${base}${path}`, { waitUntil: "networkidle" });
        await page.keyboard.press("Tab");
        const first = await page.evaluate(() => ({ href: (document.activeElement as HTMLAnchorElement | null)?.getAttribute("href") ?? "" }));
        if (first.href !== "#main") problems.push(`${path}: the first Tab reaches ${JSON.stringify(first.href)}, not the skip link`);
        await page.keyboard.press("Enter");
        if (!(await page.evaluate(() => !!document.activeElement?.closest("#main"))))
          problems.push(`${path}: the skip link does not move focus into the main content`);

        await page.goto(`${base}${path}`, { waitUntil: "networkidle" });
        const seen = new Set<string>();
        for (let i = 0; i < 40; i++) {
          await page.keyboard.press("Tab");
          const focus = await page.evaluate(() => {
            const element = document.activeElement as HTMLElement | null;
            if (!element || element === document.body) return null;
            const style = getComputedStyle(element);
            const outline = style.outlineStyle !== "none" && parseFloat(style.outlineWidth) > 0;
            const ring = style.boxShadow !== "none";
            const path: string[] = [];
            for (let e: Element | null = element; e && e !== document.body; e = e.parentElement)
              path.unshift(`${e.tagName.toLowerCase()}:${[...(e.parentElement?.children ?? [])].indexOf(e)}`);
            return { key: path.join(">"), visible: outline || ring, name: (element.getAttribute("aria-label") || element.textContent || element.tagName).trim().slice(0, 40) };
          });
          if (!focus) break; // left the page (back to the address bar)
          if (!focus.visible) problems.push(`${path}: focus on "${focus.name}" is not visible`);
          seen.add(focus.key);
        }
        if (seen.size < 10) problems.push(`${path}: Tab reaches only ${seen.size} elements (a trap?)`);
      }
      await context.close();
      expect(problems).toEqual([]);
    },
    10 * minutes,
  );
});
