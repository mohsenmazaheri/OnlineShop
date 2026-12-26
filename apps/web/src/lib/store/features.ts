/**
 * Optional features of the shop as the API reports them in `/store`: only those the operator turned on and that can run.
 * Keys this web build does not know are dropped.
 */
export const featureKeys = ["imageSearch", "assistant"] as const;

export type FeatureKey = (typeof featureKeys)[number];

/** The known feature keys from the API's list, without repeats. */
export function toFeatures(value: readonly unknown[] | null | undefined): FeatureKey[] {
  return [...new Set((value ?? []).filter((k): k is FeatureKey => (featureKeys as readonly unknown[]).includes(k)))];
}

/** Whether a feature is on for this shop. */
export function featureOn(store: { features: readonly FeatureKey[] }, key: FeatureKey): boolean {
  return store.features.includes(key);
}
