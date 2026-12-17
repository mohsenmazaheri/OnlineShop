import type { ReactNode } from "react";

/**
 * The sideways-scrolling box around a wide table (WCAG 2.1.1): it takes keyboard focus, so the arrow keys scroll it even
 * when the table has no link or button, and screen readers announce it as a named region.
 */
export function TableScroll({ label, className = "", children }: { label: string; className?: string; children: ReactNode }) {
  return (
    <div role="region" aria-label={label} tabIndex={0} className={`overflow-x-auto ${className}`.trim()}>
      {children}
    </div>
  );
}
