import type { components } from '../api/schema';

type Thresholds = components['schemas']['ThresholdsDto'];

/** Display kinds map 1:1 to the DESIGN.md status palette (glyph + label, never color alone). */
export type StatusKind = 'normal' | 'borderline' | 'elevated' | 'critical';

/** BR-5 on the user's thresholds (the server computes the same rule for averages; this is for single values). */
export function classify(
  systolic: number,
  diastolic: number,
  t: Thresholds,
): Exclude<StatusKind, 'critical'> {
  if (systolic < t.normalSystolicBelow && diastolic < t.normalDiastolicBelow) return 'normal';
  if (systolic >= t.elevatedSystolicFrom || diastolic >= t.elevatedDiastolicFrom) return 'elevated';
  return 'borderline';
}

/** BR-7. */
export function isCritical(systolic: number, diastolic: number, t: Thresholds): boolean {
  return systolic >= t.criticalSystolicFrom || diastolic >= t.criticalDiastolicFrom;
}

/** Reading plausibility ranges (BR-1). Mirrors the domain constants; the server stays authoritative. */
export const RANGES = {
  systolic: { min: 60, max: 260 },
  diastolic: { min: 30, max: 160 },
  pulse: { min: 30, max: 220 },
  noteMax: 500,
} as const;
