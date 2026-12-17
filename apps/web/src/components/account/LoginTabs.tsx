"use client";

import { useId, useState, type KeyboardEvent } from "react";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { LoginForm } from "./LoginForm";
import { PhoneCodeForm } from "./PhoneCodeForm";
import { TwoFactorStep } from "./TwoFactorStep";

type Method = "code" | "password";
const methods: readonly Method[] = ["code", "password"];

/**
 * The tab a key moves to (WAI-ARIA tabs): the arrows step through them in reading order (so in a right-to-left page
 * the left arrow goes to the next tab), wrapping around; Home and End go to the ends. Null for any other key.
 */
export function tabAfterKey(key: string, current: number, count: number, rtl: boolean): number | null {
  const forward = rtl ? "ArrowLeft" : "ArrowRight";
  const back = rtl ? "ArrowRight" : "ArrowLeft";
  if (key === forward) return (current + 1) % count;
  if (key === back) return (current - 1 + count) % count;
  if (key === "Home") return 0;
  if (key === "End") return count - 1;
  return null;
}

type Props = {
  locale: string;
  texts: Dictionary["account"];
  returnTo: string;
  /** SMS codes are offered only when the shop has an SMS provider. */
  phoneCode: boolean;
  initial?: Method;
  /** Start at the second step (a provider sign-in that needs the authenticator redirects here). */
  twoFactor?: boolean;
};

/**
 * Sign-in by SMS code (when available, shown first: it also creates the account) or by password,
 * followed by the authenticator step when the account has two-step sign-in on.
 */
export function LoginTabs({ locale, texts, returnTo, phoneCode, initial, twoFactor = false }: Props) {
  const [method, setMethod] = useState<Method>(phoneCode ? (initial ?? "code") : "password");
  const [secondStep, setSecondStep] = useState(twoFactor);
  const toSecondStep = () => setSecondStep(true);
  const id = useId();

  if (secondStep) return <TwoFactorStep texts={texts} returnTo={returnTo} />;

  if (!phoneCode) return <LoginForm locale={locale} texts={texts} returnTo={returnTo} onTwoFactorRequired={toSecondStep} />;

  // Only the selected tab is a Tab stop; the arrow keys choose (and focus) the others.
  const onKeyDown = (event: KeyboardEvent<HTMLButtonElement>) => {
    const rtl = getComputedStyle(event.currentTarget).direction === "rtl";
    const next = tabAfterKey(event.key, methods.indexOf(method), methods.length, rtl);
    if (next === null) return;
    event.preventDefault();
    setMethod(methods[next]);
    document.getElementById(`${id}-tab-${methods[next]}`)?.focus();
  };

  const tab = (value: Method, label: string) => (
    <button
      type="button"
      role="tab"
      id={`${id}-tab-${value}`}
      aria-selected={method === value}
      aria-controls={`${id}-panel`}
      tabIndex={method === value ? 0 : -1}
      onClick={() => setMethod(value)}
      onKeyDown={onKeyDown}
      className={`h-10 flex-1 rounded-lg text-sm font-medium transition ${
        method === value ? "bg-surface shadow-sm" : "text-muted hover:text-foreground"
      }`}
    >
      {label}
    </button>
  );

  return (
    <div className="flex flex-col gap-5">
      <div role="tablist" aria-label={texts.loginTitle} className="flex gap-1 rounded-xl bg-background p-1">
        {tab("code", texts.withCode)}
        {tab("password", texts.withPassword)}
      </div>
      <div role="tabpanel" id={`${id}-panel`} aria-labelledby={`${id}-tab-${method}`}>
        {method === "code" ? (
          <PhoneCodeForm locale={locale} texts={texts} mode="signIn" returnTo={returnTo} onTwoFactorRequired={toSecondStep} />
        ) : (
          <LoginForm locale={locale} texts={texts} returnTo={returnTo} onTwoFactorRequired={toSecondStep} />
        )}
      </div>
    </div>
  );
}
