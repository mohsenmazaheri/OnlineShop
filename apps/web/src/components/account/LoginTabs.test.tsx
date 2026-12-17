// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { LoginTabs, tabAfterKey } from "./LoginTabs";

vi.mock("./LoginForm", () => ({ LoginForm: () => <p>password form</p> }));
vi.mock("./PhoneCodeForm", () => ({ PhoneCodeForm: () => <p>code form</p> }));
vi.mock("./TwoFactorStep", () => ({ TwoFactorStep: () => <p>second step</p> }));

const texts = { loginTitle: "Sign in", withCode: "With an SMS code", withPassword: "With a password" } as Dictionary["account"];

afterEach(cleanup);

describe("tabAfterKey", () => {
  it("steps in reading order, wraps, and jumps with Home/End", () => {
    expect(tabAfterKey("ArrowRight", 0, 2, false)).toBe(1);
    expect(tabAfterKey("ArrowRight", 1, 2, false)).toBe(0);
    expect(tabAfterKey("ArrowLeft", 0, 2, false)).toBe(1);
    expect(tabAfterKey("ArrowLeft", 0, 2, true)).toBe(1); // right to left: left is forward
    expect(tabAfterKey("ArrowRight", 1, 2, true)).toBe(0);
    expect(tabAfterKey("Home", 1, 2, false)).toBe(0);
    expect(tabAfterKey("End", 0, 2, true)).toBe(1);
    expect(tabAfterKey("Enter", 0, 2, false)).toBeNull();
  });
});

describe("LoginTabs", () => {
  it("is a named tab list whose selected tab alone is a Tab stop and labels the panel", () => {
    render(<LoginTabs locale="en" texts={texts} returnTo="/en" phoneCode />);
    expect(screen.getByRole("tablist", { name: "Sign in" })).toBeTruthy();
    const [code, password] = screen.getAllByRole("tab");
    expect(code.getAttribute("aria-selected")).toBe("true");
    expect(code.tabIndex).toBe(0);
    expect(password.tabIndex).toBe(-1);
    const panel = screen.getByRole("tabpanel", { name: "With an SMS code" });
    expect(code.getAttribute("aria-controls")).toBe(panel.id);
    expect(panel.textContent).toBe("code form");
  });

  it("moves to the next tab with the arrow keys and focuses it", () => {
    render(<LoginTabs locale="en" texts={texts} returnTo="/en" phoneCode />);
    fireEvent.keyDown(screen.getByRole("tab", { name: "With an SMS code" }), { key: "ArrowRight" });
    const password = screen.getByRole("tab", { name: "With a password" });
    expect(password.getAttribute("aria-selected")).toBe("true");
    expect(password.tabIndex).toBe(0);
    expect(document.activeElement).toBe(password);
    expect(screen.getByRole("tabpanel").textContent).toBe("password form");
  });

  it("shows only the password form without SMS", () => {
    render(<LoginTabs locale="en" texts={texts} returnTo="/en" phoneCode={false} />);
    expect(screen.queryByRole("tablist")).toBeNull();
    expect(screen.getByText("password form")).toBeTruthy();
  });
});
