import { useState, type ChangeEvent } from 'react';
import { pl } from '../i18n/pl';
import { applyTheme, readTheme, type ThemeChoice } from '../theme/theme';
import styles from './ThemeToggle.module.css';

export function ThemeToggle() {
  const [choice, setChoice] = useState<ThemeChoice>(readTheme);

  function onChange(e: ChangeEvent<HTMLSelectElement>) {
    const next = e.target.value as ThemeChoice;
    setChoice(next);
    applyTheme(next);
  }

  return (
    <label className={styles.wrap}>
      <span className={styles.text}>{pl.theme.label}</span>
      <select className={styles.select} value={choice} onChange={onChange}>
        <option value="system">{pl.theme.system}</option>
        <option value="light">{pl.theme.light}</option>
        <option value="dark">{pl.theme.dark}</option>
      </select>
    </label>
  );
}
