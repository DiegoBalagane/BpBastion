import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '../../components/Button';
import { Field } from '../../components/Field';
import { Notice } from '../../components/Notice';
import { describeError } from '../../api/problem';
import { useCorrectReading, useRecordReading, type ReadingInput, type Slot } from '../../api/queries';
import { RANGES } from '../../lib/classification';
import { pl } from '../../i18n/pl';
import { validate, type FormValues } from './validation';
import styles from './Today.module.css';

const t = pl.today.form;

interface Props {
  slot: Slot;
  /** Calendar date shown by the card; prefilled and changeable (backfill) when adding. */
  date: string;
  today: string;
  /** Present when editing an existing reading. */
  editing?: { id: string; systolic: number; diastolic: number; pulse: number | null; note: string | null };
  onSaved: (saved: ReadingInput & { date: string }, mode: 'add' | 'edit') => void;
  onCancel: () => void;
}

export function ReadingForm({ slot, date, today, editing, onSaved, onCancel }: Props) {
  const [values, setValues] = useState<FormValues>({
    systolic: editing ? String(editing.systolic) : '',
    diastolic: editing ? String(editing.diastolic) : '',
    pulse: editing?.pulse != null ? String(editing.pulse) : '',
    note: editing?.note ?? '',
    date,
  });
  const [touched, setTouched] = useState<Partial<Record<keyof FormValues, boolean>>>({});
  const [attempted, setAttempted] = useState(false);
  const formRef = useRef<HTMLFormElement>(null);
  const record = useRecordReading();
  const correct = useCorrectReading();
  const pending = record.isPending || correct.isPending;
  const serverError = record.error ?? correct.error;
  const withDate = !editing;

  const errors = validate(values, today, withDate);
  const show = (k: keyof FormValues) => (touched[k] || attempted ? errors[k] : undefined);
  const hasErrors = Object.keys(errors).length > 0;

  useEffect(() => {
    formRef.current?.querySelector<HTMLInputElement>('input')?.focus();
  }, []);

  const set = (k: keyof FormValues) => ({
    value: values[k],
    onChange: (e: { target: { value: string } }) => setValues((p) => ({ ...p, [k]: e.target.value })),
    onBlur: () => setTouched((p) => ({ ...p, [k]: true })),
  });

  function submit(e: FormEvent) {
    e.preventDefault();
    setAttempted(true);
    if (hasErrors) {
      // Let React paint aria-invalid first, then move focus to the first problem.
      requestAnimationFrame(() =>
        formRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(),
      );
      return;
    }
    const input: ReadingInput = {
      systolic: Number(values.systolic),
      diastolic: Number(values.diastolic),
      pulse: values.pulse.trim() === '' ? null : Number(values.pulse),
      note: values.note.trim() === '' ? null : values.note.trim(),
    };
    const done = () => onSaved({ ...input, date: values.date }, editing ? 'edit' : 'add');
    if (editing) correct.mutate({ id: editing.id, ...input }, { onSuccess: done });
    else record.mutate({ ...input, date: values.date, slot }, { onSuccess: done });
  }

  const title = editing ? t.titleEdit : t.titleAdd;
  return (
    <form ref={formRef} onSubmit={submit} noValidate className={styles.form} aria-label={title}>
      <h3>{title}</h3>
      {attempted && hasErrors ? (
        <Notice role="alert" tone="error">
          {t.summary}
        </Notice>
      ) : null}
      {serverError ? <Notice tone="error">{`${t.serverFailed} ${describeError(serverError)}`}</Notice> : null}
      <div className={styles.pair}>
        <Field
          label={t.systolic}
          inputMode="numeric"
          spellCheck={false}
          autoComplete="off"
          maxLength={3}
          error={show('systolic')}
          {...set('systolic')}
        />
        <Field
          label={t.diastolic}
          inputMode="numeric"
          spellCheck={false}
          autoComplete="off"
          maxLength={3}
          error={show('diastolic')}
          {...set('diastolic')}
        />
      </div>
      <Field
        label={t.pulse}
        inputMode="numeric"
        spellCheck={false}
        autoComplete="off"
        maxLength={3}
        error={show('pulse')}
        {...set('pulse')}
      />
      <Field
        label={t.note}
        autoComplete="off"
        maxLength={RANGES.noteMax + 20}
        error={show('note')}
        {...set('note')}
      />
      {withDate ? (
        <Field
          label={t.date}
          hint={t.dateHint}
          type="date"
          max={today}
          error={show('date')}
          {...set('date')}
        />
      ) : null}
      <div className={styles.actions}>
        <Button type="submit" disabled={pending}>
          {pending ? t.saving : editing ? t.saveEdit : t.save}
        </Button>
        <Button variant="secondary" onClick={onCancel} disabled={pending}>
          {pl.today.cancel}
        </Button>
      </div>
    </form>
  );
}
