import { describe, expect, it } from "vitest";
import { draftTotals, linesBody, parseAmount, todayIso } from "./entry";

const line = (accountId: string, debit: string, credit: string, memo = "") => ({ accountId, debit, credit, memo });

describe("journal entry form", () => {
  it("reads amounts typed in any digits", () => {
    expect(parseAmount("1,250.50")).toBe(1250.5);
    expect(parseAmount("۱٬۲۵۰٫۵")).toBe(1250.5);
    expect(parseAmount(" ")).toBe(0);
    expect(parseAmount("12.345")).toBeNull();
    expect(parseAmount("-5")).toBeNull();
    expect(parseAmount("abc")).toBeNull();
  });

  it("adds up debits and credits in cents and says what is missing", () => {
    expect(draftTotals([line("a", "0.1", ""), line("b", "0.2", ""), line("c", "", "0.3")])).toEqual({
      debit: 0.3, credit: 0.3, difference: 0, balanced: true, valid: true,
    });
    expect(draftTotals([line("a", "100", ""), line("b", "", "90")])).toMatchObject({ difference: 10, balanced: false, valid: true });
    // Both sides on one line, or an account without an amount, is not a valid line.
    expect(draftTotals([line("a", "5", "5"), line("b", "", "")]).valid).toBe(false);
    // An empty row (no account) is just ignored.
    expect(draftTotals([line("a", "5", ""), line("b", "", "5"), line("", "", "")]).valid).toBe(true);
  });

  it("sends only the lines that name an account", () => {
    expect(linesBody([line("a", "۵", "", " rent "), line("", "1", "")])).toEqual([{ accountId: "a", debit: 5, credit: 0, memo: "rent" }]);
    expect(todayIso(new Date("2026-12-15T23:00:00Z"))).toBe("2026-12-15");
  });
});
