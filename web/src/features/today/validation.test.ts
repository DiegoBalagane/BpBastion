import { describe, expect, it } from 'vitest';
import { pl } from '../../i18n/pl';
import { validate, type FormValues } from './validation';

const e = pl.today.form.errors;
const TODAY = '2026-12-20';
const ok: FormValues = { systolic: '120', diastolic: '80', pulse: '', note: '', date: TODAY };
const run = (over: Partial<FormValues>, withDate = false) => validate({ ...ok, ...over }, TODAY, withDate);

describe('reading form validation (BR-1, BR-2, BR-4)', () => {
  it('accepts a plausible reading with no pulse', () => {
    expect(run({})).toEqual({});
  });

  it('requires systolic and diastolic', () => {
    expect(run({ systolic: '', diastolic: ' ' })).toEqual({ systolic: e.required, diastolic: e.required });
  });

  it.each(['12.5', '1e2', '-5', 'abc'])('rejects non-integer %s', (v) => {
    expect(run({ systolic: v }).systolic).toBe(e.integer);
  });

  it.each([
    ['59', e.systolicRange],
    ['60', undefined],
    ['260', undefined],
    ['261', e.systolicRange],
  ] as const)('systolic %s -> %s', (v, msg) => {
    expect(run({ systolic: v, diastolic: '30' }).systolic).toBe(msg);
  });

  it('bounds diastolic 30..160 and pulse 30..220', () => {
    expect(run({ diastolic: '29' }).diastolic).toBe(e.diastolicRange);
    expect(run({ diastolic: '161', systolic: '260' }).diastolic).toBe(e.diastolicRange);
    expect(run({ pulse: '29' }).pulse).toBe(e.pulseRange);
    expect(run({ pulse: '221' }).pulse).toBe(e.pulseRange);
    expect(run({ pulse: '220' }).pulse).toBeUndefined();
  });

  it('requires systolic to be higher than diastolic (BR-2)', () => {
    expect(run({ systolic: '80', diastolic: '80' }).diastolic).toBe(e.order);
    expect(run({ systolic: '79', diastolic: '80' }).diastolic).toBe(e.order);
    expect(run({ systolic: '81', diastolic: '80' }).diastolic).toBeUndefined();
  });

  it('limits the note to 500 characters', () => {
    expect(run({ note: 'x'.repeat(500) }).note).toBeUndefined();
    expect(run({ note: 'x'.repeat(501) }).note).toBe(e.noteLength);
  });

  it('validates the backfill date only when it is shown', () => {
    expect(run({ date: '2026-12-21' }, true).date).toBe(e.dateFuture);
    expect(run({ date: '' }, true).date).toBe(e.dateRequired);
    expect(run({ date: '2026-12-21' }, false).date).toBeUndefined();
  });
});
