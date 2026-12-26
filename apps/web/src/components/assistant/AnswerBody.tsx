import Link from "next/link";
import { displayMoney } from "@/components/product/Price";
import { answerBlocks, type AssistantMessage } from "@/lib/assistant/assistant";
import { productPath } from "@/lib/catalog/product-path";
import { renderInline } from "@/lib/content/markdown";
import type { DisplayCurrency } from "@/lib/currency/display";
import { imageVariant } from "@/lib/media/image";

/** The text of an answer: paragraphs, lists and bold words; never HTML, and links only where the shop itself puts them. */
export function AnswerBody({ text }: { text: string }) {
  return (
    <div dir="auto" className="flex flex-col gap-2 break-words">
      {answerBlocks(text).map((block, i) => {
        if ("items" in block) {
          const List = block.kind;
          return (
            <List key={i} className={`flex flex-col gap-1 ps-5 ${block.kind === "ul" ? "list-disc" : "list-decimal"}`}>
              {block.items.map((item, j) => (
                <li key={j}>{renderInline(item, `${i}-${j}`)}</li>
              ))}
            </List>
          );
        }
        return <p key={i}>{renderInline(block.text, `b${i}`)}</p>;
      })}
    </div>
  );
}

type ProductsProps = { products: AssistantMessage["products"]; locale: string; money: DisplayCurrency; texts: { products: string; outOfStock: string }; onOpen?: () => void };

/** The products an answer names, with today's price and stock, each a link to its page. */
export function AnswerProducts({ products, locale, money, texts, onOpen }: ProductsProps) {
  if (products.length === 0) return null;
  return (
    <ul aria-label={texts.products} className="flex flex-col gap-2">
      {products.map((p) => (
        <li key={p.number}>
          <Link href={productPath(locale, p.number, p.slug)} onClick={onOpen} className="flex items-center gap-3 rounded-xl border border-border bg-surface p-2 hover:border-primary">
            <span className="size-14 shrink-0 overflow-hidden rounded-lg bg-surface-muted">
              {p.imageUrl && (
                // eslint-disable-next-line @next/next/no-img-element -- the shop's own media file in a fixed box
                <img src={imageVariant(p.imageUrl, 300)} alt="" width={56} height={56} loading="lazy" className="size-full object-cover" />
              )}
            </span>
            <span className="flex min-w-0 flex-1 flex-col gap-0.5">
              <span className="line-clamp-2 text-sm leading-snug">{p.name}</span>
              <span className="flex flex-wrap items-center gap-x-2 text-sm">
                <strong>{displayMoney(p.price, money, locale)}</strong>
                {!p.inStock && <span className="text-xs text-muted">{texts.outOfStock}</span>}
              </span>
            </span>
          </Link>
        </li>
      ))}
    </ul>
  );
}
