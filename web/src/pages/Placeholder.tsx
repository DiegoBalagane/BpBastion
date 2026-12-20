import { pl } from '../i18n/pl';
import styles from './Pages.module.css';

/** Foundation-only page: the real views arrive in later sessions. */
export function Placeholder({ title, body }: { title: string; body: string }) {
  return (
    <section>
      <h1>{title}</h1>
      <div className={styles.empty} role="status">
        <p>{body}</p>
        <p className={styles.soon}>{pl.pages.comingSoon}</p>
      </div>
    </section>
  );
}
