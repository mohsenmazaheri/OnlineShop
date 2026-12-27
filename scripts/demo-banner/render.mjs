// Draws the demo shop's banner (banner.html, a path traced three.js scene) in the installed Chrome and writes it in the sizes of an
// uploaded picture to apps/web/public/demo/brand/hero. Needs a graphics card. After npm ci here and in apps/web:
//   node scripts/demo-banner/render.mjs [--samples 1200] [--width 2400] [--out folder] [--draft]
import { existsSync, mkdirSync, readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { dirname, extname, join, normalize } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const web = join(here, "../../apps/web");
const require = createRequire(join(web, "package.json"));
const { chromium } = require("playwright-core");
const sharp = require("sharp");

const option = (name, fallback) => { const i = process.argv.indexOf(`--${name}`); return i < 0 ? fallback : process.argv[i + 1]; };
const samples = Number(option("samples", "1200"));
const draft = process.argv.includes("--draft");
const out = option("out", join(web, "public/demo/brand/hero"));
const wide = Number(option("width", "2400"));
const size = { width: wide, height: Math.round(wide * 0.525) };

// The path tracing program takes minutes to compile the first time; the profile folder keeps it for the next runs.
const browser = await chromium.launchPersistentContext(join(here, draft ? ".profile/draft" : ".profile/full"), {
  channel: "chrome",
  viewport: size,
  args: ["--ignore-gpu-blocklist", "--use-angle=d3d11", "--force_high_performance_gpu", "--disable-gpu-watchdog"],
});
let drawn;
try {
  const page = await browser.newPage();
  page.on("pageerror", (error) => console.error(error.message));
  page.on("console", (message) => ["error", "info"].includes(message.type()) && console.error(message.text()));
  // Nothing leaves this machine: the page and the libraries come from disk.
  await page.route("**/*", (route) => {
    const path = new URL(route.request().url()).pathname;
    let file = path === "/" ? join(here, "banner.html") : normalize(join(here, "node_modules", path));
    if (!extname(file)) file += ".js";
    if (!file.startsWith(here) || !existsSync(file)) return route.fulfill({ status: 404, body: "" });
    return route.fulfill({ body: readFileSync(file), contentType: path === "/" ? "text/html; charset=utf-8" : "text/javascript" });
  });
  await page.goto(`http://banner.test/?width=${size.width}&height=${size.height}&samples=${samples}${draft ? "&draft" : ""}`);
  await page.waitForFunction(() => document.title === "ok", null, { timeout: Number(option("minutes", "15")) * 60_000, polling: 500 })
    .catch(async (error) => { throw new Error(`${error.message} (samples so far: ${await page.title()})`); });
  drawn = Buffer.from((await page.evaluate(() => document.querySelector("canvas").toDataURL("image/png"))).split(",")[1], "base64");
} finally {
  await browser.close();
}

mkdirSync(out, { recursive: true });
for (const width of [1200, 600, 300])
  await sharp(drawn).resize({ width }).webp({ quality: 88, alphaQuality: 95, effort: 6 }).toFile(join(out, `${width}.webp`));
console.log(`Written to ${out}`);
