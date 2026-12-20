import { pl } from '../i18n/pl';
import { Button } from './Button';
import { Notice } from './Notice';
import styles from './ErrorPanel.module.css';

export function ErrorPanel({
  message,
  actionLabel = pl.errors.retry,
  onAction,
  withDisclaimer = false,
}: {
  message: string;
  actionLabel?: string;
  onAction?: () => void;
  /** Set when rendered outside the app shell (no footer). */
  withDisclaimer?: boolean;
}) {
  return (
    <section aria-labelledby="error-title" className={styles.panel}>
      <h1 id="error-title">{pl.errors.title}</h1>
      <Notice>
        <p>{message}</p>
      </Notice>
      {onAction ? <Button onClick={onAction}>{actionLabel}</Button> : null}
      {withDisclaimer ? <p className={styles.disclaimer}>{pl.disclaimer}</p> : null}
    </section>
  );
}
