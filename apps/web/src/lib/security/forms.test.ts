import { readdirSync, readFileSync } from "node:fs";
import { join, relative, resolve } from "node:path";
import { describe, expect, it } from "vitest";

const root = resolve(__dirname, "../..");

function sources(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const path = join(dir, entry.name);
    if (entry.isDirectory()) return sources(path);
    return entry.name.endsWith(".tsx") && !entry.name.includes(".test.") ? [path] : [];
  });
}

/** Every <form …> start tag of the app with its file and line. */
function forms(): { where: string; attributes: string }[] {
  return sources(root).flatMap((file) => {
    const text = readFileSync(file, "utf8");
    return [...text.matchAll(/<form\b([^>]*)>/g)].map((m) => ({
      where: `${relative(root, file)}:${text.slice(0, m.index).split("\n").length}`,
      attributes: m[1],
    }));
  });
}

describe("forms", () => {
  /**
   * A form without a method submits with GET: sent before hydration (or without JavaScript) its fields, passwords and
   * email addresses included, would land in the address, the history, server logs and Referer headers (OWASP A04;
   * ZAP 10024). Forms the browser code handles therefore say method="post"; only search and filter forms use GET.
   */
  it("that script code handles are POST forms, so typed values never reach the address", () => {
    const all = forms();
    expect(all.length).toBeGreaterThan(50);
    const scripted = all.filter((f) => /\bonSubmit=/.test(f.attributes));
    expect(scripted.filter((f) => !/\bmethod="post"/.test(f.attributes)).map((f) => f.where)).toEqual([]);
  });

  it("all say how they submit (no default GET by accident)", () => {
    expect(forms().filter((f) => !/\bmethod=|\baction=/.test(f.attributes)).map((f) => f.where)).toEqual([]);
  });
});
