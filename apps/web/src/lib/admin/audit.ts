/** Helpers of the back-office change log page: filters from the address and back. Pure. */

export const auditActions = ["Created", "Updated", "Deleted"] as const;

export type AuditActionName = (typeof auditActions)[number];

export type AuditFilters = { from: string; to: string; actor: string; entity: string; action: AuditActionName | ""; q: string };

const first = (value: string | string[] | undefined) => (Array.isArray(value) ? (value[0] ?? "") : (value ?? ""));
const isoDate = (value: string) => (/^\d{4}-\d{2}-\d{2}$/.test(value) ? value : "");

/** The filters and page from the page's search parameters; anything malformed is dropped. */
export function readAuditFilters(query: Record<string, string | string[] | undefined>): { filters: AuditFilters; page: number } {
  const action = first(query.action);
  const entity = first(query.entity);
  return {
    filters: {
      from: isoDate(first(query.from)),
      to: isoDate(first(query.to)),
      actor: first(query.actor).slice(0, 450),
      entity: /^[A-Za-z]{1,100}$/.test(entity) ? entity : "",
      action: (auditActions as readonly string[]).includes(action) ? (action as AuditActionName) : "",
      q: first(query.q).trim().slice(0, 100),
    },
    page: Math.max(1, Number.parseInt(first(query.page), 10) || 1),
  };
}

/** The search part for the API call or a page link: only the filters that are set, and the page after the first. */
export function auditSearch(filters: AuditFilters, page = 1): string {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(filters)) if (value) params.set(key, value);
  if (page > 1) params.set("page", String(page));
  return params.toString();
}

/** A kind of item in the reader's language, or its own name when there is no translation. */
export function entityName(names: Record<string, string>, type: string): string {
  return names[type] ?? type;
}
