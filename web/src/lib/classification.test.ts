import { describe, expect, it } from 'vitest';
import { settings } from '../test/fixtures';
import { classify, isCritical } from './classification';

const t = settings().thresholds; // 130/80 normal, 135/85 elevated, 180/110 critical

describe('classify (BR-5)', () => {
  it.each([
    [129, 79, 'normal'],
    [130, 79, 'borderline'],
    [129, 80, 'borderline'],
    [134, 84, 'borderline'],
    [135, 70, 'elevated'],
    [120, 85, 'elevated'],
  ] as const)('%i/%i is %s', (s, d, expected) => {
    expect(classify(s, d, t)).toBe(expected);
  });

  it('uses the user thresholds, not the defaults', () => {
    expect(classify(135, 80, { ...t, normalSystolicBelow: 140, elevatedSystolicFrom: 150 })).toBe(
      'borderline',
    );
  });
});

describe('isCritical (BR-7)', () => {
  it.each([
    [179, 109, false],
    [180, 100, true],
    [150, 110, true],
  ] as const)('%i/%i -> %s', (s, d, expected) => {
    expect(isCritical(s, d, t)).toBe(expected);
  });
});
