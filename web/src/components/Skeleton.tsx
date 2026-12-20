import { pl } from '../i18n/pl';
import styles from './Skeleton.module.css';

/** Static placeholder block (no shimmer: calm by default, and nothing to disable for reduced motion). */
export function Skeleton({ size = 'card' }: { size?: 'card' | 'chart' }) {
  return (
    <div className={`${styles.block} ${styles[size]}`} role="status" aria-busy="true">
      <span className={styles.sr}>{pl.a11y.loading}</span>
    </div>
  );
}
