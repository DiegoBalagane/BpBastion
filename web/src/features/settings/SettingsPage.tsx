import { useQuery } from '@tanstack/react-query';
import { describeError } from '../../api/problem';
import { settingsQuery } from '../../api/queries';
import { Button } from '../../components/Button';
import { Notice } from '../../components/Notice';
import { Skeleton } from '../../components/Skeleton';
import { pl } from '../../i18n/pl';
import { ConsentSection } from './ConsentSection';
import { DataSection } from './DataSection';
import { MfaSection } from './MfaSection';
import { SettingsForm } from './SettingsForm';
import styles from './Settings.module.css';

export default function SettingsPage() {
  const settings = useQuery(settingsQuery());

  return (
    <section aria-labelledby="settings-title" className={styles.page}>
      <h1 id="settings-title">{pl.pages.settings.title}</h1>
      <p className={styles.lead}>{pl.settings.lead}</p>

      {settings.isError ? (
        <div className={styles.stack}>
          <Notice>{`${pl.settings.loadFailed} ${describeError(settings.error)}`}</Notice>
          <Button onClick={() => void settings.refetch()}>{pl.errors.retry}</Button>
        </div>
      ) : !settings.data ? (
        <Skeleton />
      ) : (
        <>
          <SettingsForm settings={settings.data} />
          <MfaSection />
          <ConsentSection />
          <DataSection />
        </>
      )}
    </section>
  );
}
