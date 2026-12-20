import type { ComponentPropsWithRef } from 'react';
import styles from './Notice.module.css';

interface Props extends ComponentPropsWithRef<'div'> {
  tone?: 'error' | 'info';
}

/** Inline message. Always carries an icon glyph and text, never color alone. */
export function Notice({ children, tone = 'error', ...rest }: Props) {
  return (
    <div
      role={tone === 'error' ? 'alert' : 'status'}
      className={`${styles.notice} ${styles[tone]}`}
      {...rest}
    >
      <span aria-hidden="true" className={styles.icon}>
        {tone === 'error' ? '⚠' : 'ℹ'}
      </span>
      <div>{children}</div>
    </div>
  );
}
