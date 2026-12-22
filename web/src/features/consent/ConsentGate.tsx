import { useState, type FormEvent } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Outlet } from 'react-router';
import { describeError } from '../../api/problem';
import { consentQuery, useGrantConsent } from '../../api/queries';
import { Button } from '../../components/Button';
import { Notice } from '../../components/Notice';
import { Spinner } from '../../components/Spinner';
import { consentPl } from '../../i18n/privacy';
import { pl } from '../../i18n/pl';
import { CONSENT_VERSION } from '../../lib/consent';
import { DataSection } from '../settings/DataSection';
import { ConsentCheckbox } from './ConsentCheckbox';
import styles from './Consent.module.css';

/**
 * Nothing with health data is shown until the current consent is in force (ADR 0042): accounts that never gave it and
 * those that withdrew it get this screen, with export and account deletion still available.
 */
export function ConsentGate() {
  const consent = useQuery(consentQuery());

  if (consent.data?.granted) return <Outlet />;
  if (consent.data) return <AskForConsent />;
  if (consent.isError) {
    return (
      <div className={styles.gate}>
        <Notice>{`${consentPl.loadFailed} ${describeError(consent.error)}`}</Notice>
        <Button onClick={() => void consent.refetch()}>{pl.errors.retry}</Button>
      </div>
    );
  }
  return <Spinner />;
}

function AskForConsent() {
  const [accepted, setAccepted] = useState(false);
  const [missing, setMissing] = useState(false);
  const grant = useGrantConsent();

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setMissing(!accepted);
    if (accepted) grant.mutate(CONSENT_VERSION);
  };

  return (
    <section className={styles.gate} aria-labelledby="consent-title">
      <h1 id="consent-title">{consentPl.gateTitle}</h1>
      <p>{consentPl.gateLead}</p>
      <form noValidate onSubmit={submit} className={styles.card}>
        {grant.isError ? <Notice>{describeError(grant.error)}</Notice> : null}
        <ConsentCheckbox
          checked={accepted}
          onChange={setAccepted}
          error={missing && !accepted ? consentPl.required : undefined}
        />
        <Button type="submit" disabled={grant.isPending}>
          {grant.isPending ? consentPl.saving : consentPl.gateSubmit}
        </Button>
      </form>
      <DataSection />
    </section>
  );
}
