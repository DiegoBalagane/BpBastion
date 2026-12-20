import { useState } from 'react';
import { Button } from '../../components/Button';
import { Field } from '../../components/Field';
import { Notice } from '../../components/Notice';
import { PRESETS, isValidRange, type Preset } from './range';
import { pl } from '../../i18n/pl';
import styles from './History.module.css';

const t = pl.history;
interface Props {
  preset: Preset;
  from: string;
  to: string;
  today: string;
  onPreset: (p: Exclude<Preset, 'custom'>) => void;
  onCustom: (from: string, to: string) => void;
  onOpenCustom: () => void;
}

export function RangeSelector({ preset, from, to, today, onPreset, onCustom, onOpenCustom }: Props) {
  const [draftFrom, setDraftFrom] = useState(from);
  const [draftTo, setDraftTo] = useState(to);
  const [invalid, setInvalid] = useState(false);

  return (
    <div className={styles.range}>
      <fieldset className={styles.segment}>
        <legend>{t.range}</legend>
        <div className={styles.segmentRow}>
          {PRESETS.map((p) => (
            <label key={p.value} className={styles.segmentItem}>
              <input
                type="radio"
                name="range"
                value={p.value}
                checked={preset === p.value}
                onChange={() => (p.value === 'custom' ? onOpenCustom() : onPreset(p.value))}
              />
              <span>{p.label}</span>
            </label>
          ))}
        </div>
      </fieldset>
      {preset === 'custom' ? (
        <form
          className={styles.custom}
          noValidate
          onSubmit={(e) => {
            e.preventDefault();
            if (isValidRange(draftFrom, draftTo, today)) {
              setInvalid(false);
              onCustom(draftFrom, draftTo);
            } else setInvalid(true);
          }}
        >
          <Field
            label={t.from}
            type="date"
            max={today}
            value={draftFrom}
            onChange={(e) => setDraftFrom(e.target.value)}
          />
          <Field
            label={t.to}
            type="date"
            max={today}
            value={draftTo}
            onChange={(e) => setDraftTo(e.target.value)}
          />
          <Button type="submit">{t.apply}</Button>
          {invalid ? <Notice tone="error">{t.invalidRange}</Notice> : null}
        </form>
      ) : null}
    </div>
  );
}
