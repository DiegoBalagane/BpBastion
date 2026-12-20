import { useId } from 'react';
import styles from './Segmented.module.css';

interface Option<T extends string> {
  value: T;
  label: string;
}

interface Props<T extends string> {
  legend: string;
  options: readonly Option<T>[];
  value: T;
  onChange: (value: T) => void;
}

/** Radio group styled as buttons: native keyboard model (arrows), a ✓ cue besides color for the selected one. */
export function Segmented<T extends string>({ legend, options, value, onChange }: Props<T>) {
  const name = useId();
  return (
    <fieldset className={styles.segment}>
      <legend>{legend}</legend>
      <div className={styles.row}>
        {options.map((o) => (
          <label key={o.value} className={styles.item}>
            <input
              type="radio"
              name={name}
              value={o.value}
              checked={value === o.value}
              onChange={() => onChange(o.value)}
            />
            <span>{o.label}</span>
          </label>
        ))}
      </div>
    </fieldset>
  );
}
