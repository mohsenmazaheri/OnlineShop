// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { TextWithLink } from "./TextWithLink";

afterEach(cleanup);

describe("TextWithLink", () => {
  it("puts the link where the token is", () => {
    const { container } = render(<TextWithLink text="با ثبت سفارش، {terms} را می‌پذیرید." token="{terms}" href="/fa/terms" label="قوانین فروشگاه" />);
    expect(container.textContent).toBe("با ثبت سفارش، قوانین فروشگاه را می‌پذیرید.");
    expect(screen.getByRole("link", { name: "قوانین فروشگاه" }).getAttribute("href")).toBe("/fa/terms");
  });

  it("adds the link after a text without the token", () => {
    const { container } = render(<TextWithLink text="Terms:" token="{terms}" href="/en/terms" label="read" />);
    expect(container.textContent).toBe("Terms: read");
  });
});
