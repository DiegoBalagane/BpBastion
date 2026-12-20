import { pl } from '../i18n/pl';
import styles from './Spinner.module.css';

export function Spinner() {
  return (
    <div className={styles.wrap} role="status" aria-live="polite">
      <span className={styles.dot} aria-hidden="true" />
      <span>{pl.a11y.loading}</span>
    </div>
  );
}
