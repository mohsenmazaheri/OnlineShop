// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { TableScroll } from "./TableScroll";

describe("TableScroll", () => {
  it("is a named, focusable scrolling region around its table", () => {
    render(
      <TableScroll label="Stock movements" className="rounded-2xl">
        <table>
          <tbody>
            <tr>
              <td>1</td>
            </tr>
          </tbody>
        </table>
      </TableScroll>,
    );
    const region = screen.getByRole("region", { name: "Stock movements" });
    expect(region.tabIndex).toBe(0);
    expect(region.className).toBe("overflow-x-auto rounded-2xl");
    expect(region.querySelector("table")).not.toBeNull();
  });
});
