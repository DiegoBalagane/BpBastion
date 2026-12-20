import { pl } from '../i18n/pl';
import { STATUS_GLYPH } from '../lib/statusGlyph';
import type { StatusKind } from '../lib/classification';
import styles from './StatusBadge.module.css';

/** Neutral classification label: glyph shape + text + color, so it survives color-blindness and grayscale. */
export function StatusBadge({ kind }: { kind: StatusKind }) {
  return (
    <span className={`${styles.badge} ${styles[kind]}`}>
      <span aria-hidden="true">{STATUS_GLYPH[kind]}</span>
      {pl.status[kind]}
    </span>
  );
}
