import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router';
import { describeError } from '../../api/problem';
import { consentQuery, useWithdrawConsent } from '../../api/queries';
import { useAnnounce } from '../../components/Announcer';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { Notice } from '../../components/Notice';
import { pl } from '../../i18n/pl';
import { consentPl, privacyPl } from '../../i18n/privacy';
import styles from './Settings.module.css';

export function ConsentSection() {
  const consent = useQuery(consentQuery());
  const withdraw = useWithdrawConsent();
  const announce = useAnnounce();
  const [open, setOpen] = useState(false);

  return (
    <section aria-labelledby="set-consent" className={styles.card}>
      <h2 id="set-consent">{consentPl.sectionTitle}</h2>
      {consent.data?.grantedAt ? (
        <p>{consentPl.granted(new Date(consent.data.grantedAt).toLocaleDateString('pl-PL'))}</p>
      ) : null}
      <p>
        <Link to="/polityka-prywatnosci">{privacyPl.link}</Link>
      </p>
      <Button variant="secondary" onClick={() => setOpen(true)}>
        {consentPl.withdraw}
      </Button>

      <Dialog open={open} title={consentPl.dialogTitle} onClose={() => setOpen(false)}>
        <p>{consentPl.dialogBody}</p>
        {withdraw.isError ? <Notice>{describeError(withdraw.error)}</Notice> : null}
        <div className={styles.dialogActions}>
          <Button variant="secondary" onClick={() => setOpen(false)} disabled={withdraw.isPending}>
            {pl.common.cancel}
          </Button>
          <Button
            className={styles.dangerSolid}
            disabled={withdraw.isPending}
            onClick={() => withdraw.mutate(undefined, { onSuccess: () => announce(consentPl.withdrawn) })}
          >
            {withdraw.isPending ? consentPl.withdrawing : consentPl.confirmWithdraw}
          </Button>
        </div>
      </Dialog>
    </section>
  );
}
