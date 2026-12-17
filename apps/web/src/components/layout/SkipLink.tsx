/**
 * The first stop of the Tab key on every page (WCAG 2.4.1): hidden until focused, it jumps past the header and menus to
 * the page's content (the layout's `#main`, which takes focus).
 */
export function SkipLink({ label }: { label: string }) {
  return (
    <a
      href="#main"
      className="sr-only focus:not-sr-only focus:fixed focus:start-3 focus:top-3 focus:z-50 focus:rounded-[var(--radius)] focus:bg-surface focus:px-4 focus:py-2 focus:text-foreground focus:shadow-lg focus:ring-2 focus:ring-primary focus:outline-none"
    >
      {label}
    </a>
  );
}
