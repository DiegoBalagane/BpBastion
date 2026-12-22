import { privacyPl } from '../../i18n/privacy';
import { CONSENT_VERSION } from '../../lib/consent';
import styles from './Privacy.module.css';

/** Splits out the [placeholders] so that nobody mistakes them for finished text. */
function Text({ value }: { value: string }) {
  return value
    .split(/(\[[^\]]+\])/)
    .map((part, i) => (part.startsWith('[') ? <mark key={i}>{part}</mark> : part));
}

export default function PrivacyPage() {
  return (
    <article className={styles.policy} aria-labelledby="privacy-title">
      <h1 id="privacy-title">{privacyPl.title}</h1>
      <p className={styles.meta}>{privacyPl.version(CONSENT_VERSION)}</p>
      <p className={styles.draft}>{privacyPl.draft}</p>
      {privacyPl.sections.map((section) => (
        <section key={section.title}>
          <h2>{section.title}</h2>
          {section.paragraphs?.map((p) => (
            <p key={p}>
              <Text value={p} />
            </p>
          ))}
          {section.items ? (
            <ul>
              {section.items.map((item) => (
                <li key={item}>
                  <Text value={item} />
                </li>
              ))}
            </ul>
          ) : null}
        </section>
      ))}
    </article>
  );
}
