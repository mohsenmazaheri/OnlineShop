/** Helpers of the journal entry form: amounts typed in any digits, totals and the difference. Pure, shared by tests. */

export type DraftLine = { accountId: string; debit: string; credit: string; memo: string };

const digitMap: Record<string, string> = {
  "۰": "0", "۱": "1", "۲": "2", "۳": "3", "۴": "4", "۵": "5", "۶": "6", "۷": "7", "۸": "8", "۹": "9",
  "٠": "0", "١": "1", "٢": "2", "٣": "3", "٤": "4", "٥": "5", "٦": "6", "٧": "7", "٨": "8", "٩": "9",
};

/**
 * An amount as typed: Persian or Arabic digits, group separators (",", "٬", spaces) and "٫" as the decimal point are
 * fine. Empty is 0; anything else that is not a non-negative number with at most two decimals is null.
 */
export function parseAmount(text: string): number | null {
  const plain = text
    .trim()
    .replace(/[۰-۹٠-٩]/g, (d) => digitMap[d])
    .replace(/٫/g, ".")
    .replace(/[,٬\s]/g, "");
  if (plain === "") return 0;
  if (!/^\d+(\.\d{1,2})?$/.test(plain)) return null;
  return Number(plain);
}

/** Debits, credits and what is missing, in whole cents (so 0.1 + 0.2 adds up). Balanced: equal and above zero. */
export function draftTotals(lines: DraftLine[]): { debit: number; credit: number; difference: number; balanced: boolean; valid: boolean } {
  let debit = 0;
  let credit = 0;
  let valid = true;
  for (const line of lines) {
    const d = parseAmount(line.debit);
    const c = parseAmount(line.credit);
    if (d === null || c === null || (d > 0 && c > 0) || (line.accountId && d === 0 && c === 0)) valid = false;
    debit += Math.round((d ?? 0) * 100);
    credit += Math.round((c ?? 0) * 100);
  }
  return { debit: debit / 100, credit: credit / 100, difference: (debit - credit) / 100, balanced: debit > 0 && debit === credit, valid };
}

/** The API's body for the lines that name an account. */
export function linesBody(lines: DraftLine[]): { accountId: string; debit: number; credit: number; memo: string | null }[] {
  return lines
    .filter((l) => l.accountId)
    .map((l) => ({ accountId: l.accountId, debit: parseAmount(l.debit) ?? 0, credit: parseAmount(l.credit) ?? 0, memo: l.memo.trim() || null }));
}

/** Today's date as the form's yyyy-mm-dd. */
export function todayIso(now: Date = new Date()): string {
  return now.toISOString().slice(0, 10);
}
