import { RANGES } from '../../lib/classification';
import { pl } from '../../i18n/pl';

const t = pl.today.form;

export interface FormValues {
  systolic: string;
  diastolic: string;
  pulse: string;
  note: string;
  date: string;
}

type Errors = Partial<Record<keyof FormValues, string>>;

const isInt = (s: string) => /^\d+$/.test(s);

/** Client-side mirror of BR-1/BR-2/BR-4 for instant feedback; the server remains the source of truth. */
export function validate(v: FormValues, today: string, withDate: boolean): Errors {
  const e: Errors = {};
  const num = (raw: string, range: { min: number; max: number }, rangeMsg: string, required: boolean) => {
    const s = raw.trim();
    if (s === '') return required ? t.errors.required : undefined;
    if (!isInt(s)) return t.errors.integer;
    const n = Number(s);
    return n < range.min || n > range.max ? rangeMsg : undefined;
  };
  const sys = num(v.systolic, RANGES.systolic, t.errors.systolicRange, true);
  const dia = num(v.diastolic, RANGES.diastolic, t.errors.diastolicRange, true);
  const pulse = num(v.pulse, RANGES.pulse, t.errors.pulseRange, false);
  if (sys) e.systolic = sys;
  if (dia) e.diastolic = dia;
  if (pulse) e.pulse = pulse;
  if (!sys && !dia && Number(v.systolic) <= Number(v.diastolic)) e.diastolic = t.errors.order;
  if (v.note.length > RANGES.noteMax) e.note = t.errors.noteLength;
  if (withDate) {
    if (v.date === '') e.date = t.errors.dateRequired;
    else if (v.date > today) e.date = t.errors.dateFuture;
  }
  return e;
}
