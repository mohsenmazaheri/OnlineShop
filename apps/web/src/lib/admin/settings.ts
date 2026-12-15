import type { components } from "@/lib/api/schema";

export type StoreSettingsAdmin = components["schemas"]["StoreSettingsView"];
export type SaveStoreSettings = components["schemas"]["SaveStoreSettingsRequest"];

/** Form field names of the switches (one per configured provider or gateway). */
export const loginField = (key: string) => `login.${key}`;
export const gatewayField = (key: string) => `gateway.${key}`;

/**
 * The save request from the settings form. Texts go as typed (the API trims and clears empties); a switch the
 * deployment does not offer is disabled in the form, so it is not submitted and keeps its saved value.
 */
export function settingsRequest(form: FormData, view: StoreSettingsAdmin): SaveStoreSettings {
  const text = (name: string) => {
    const value = form.get(name);
    return typeof value === "string" ? value : null;
  };
  const on = (name: string, current: { on: boolean; available: boolean }) => (current.available ? form.get(name) === "on" : current.on);
  return {
    name: text("name"),
    contactEmail: text("contactEmail"),
    contactPhone: text("contactPhone"),
    address: text("address"),
    timeZone: text("timeZone"),
    emailSignUp: on("emailSignUp", view.emailSignUp),
    phoneSignUp: on("phoneSignUp", view.phoneSignUp),
    guestCheckout: on("guestCheckout", view.guestCheckout),
    sms: on("sms", view.sms),
    loginsOff: view.logins.filter((l) => form.get(loginField(l.key)) !== "on").map((l) => l.key),
    gatewaysOff: view.gateways.filter((g) => form.get(gatewayField(g.key)) !== "on").map((g) => g.key),
  };
}

/** Time zones for the picker: the runtime's list in order, keeping the saved one even when the runtime lacks it. */
export function timeZoneChoices(all: readonly string[], current: string | null | undefined): string[] {
  const zones = [...new Set(all)].filter((z) => z !== "UTC").sort();
  return current && current !== "UTC" && !zones.includes(current) ? [current, ...zones] : zones;
}

/** The IANA time zones this runtime knows (Node and browsers since 2022). */
export function runtimeTimeZones(): string[] {
  const intl = Intl as typeof Intl & { supportedValuesOf?: (key: "timeZone") => string[] };
  try {
    return intl.supportedValuesOf?.("timeZone") ?? [];
  } catch {
    return [];
  }
}
