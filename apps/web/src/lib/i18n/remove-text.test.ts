import { readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { supportedLocales } from "@/lib/i18n/config";

describe("the remove button of the admin panel", () => {
  it.each(supportedLocales)("does not speak of the staff on products and other lists (%s)", (locale) => {
    const { admin } = JSON.parse(readFileSync(join(process.cwd(), "src", "lib", "i18n", "dictionaries", `${locale}.json`), "utf8")) as { admin: Record<string, string> };
    expect(admin.remove.length).toBeLessThan(admin.removeStaff.length);
  });
});
