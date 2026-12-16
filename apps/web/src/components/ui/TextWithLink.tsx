import Link from "next/link";

/**
 * A translated sentence with one link in it: <paramref>text</paramref> holds the token (such as "{terms}") where the
 * link goes, so each language can put it where its grammar wants. Without a token the link follows the text.
 */
export function TextWithLink({ text, token, href, label, className }: { text: string; token: string; href: string; label: string; className?: string }) {
  const at = text.indexOf(token);
  const before = at < 0 ? `${text} ` : text.slice(0, at);
  const after = at < 0 ? "" : text.slice(at + token.length);
  return (
    <p className={className}>
      {before}
      <Link href={href} className="text-primary underline">
        {label}
      </Link>
      {after}
    </p>
  );
}
