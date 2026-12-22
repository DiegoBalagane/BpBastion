import { useState, type FormEvent } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../api/client';
import { describeError, toApiError } from '../../api/problem';
import { mfaStatusQuery } from '../../api/queries';
import { refreshSession } from '../../auth/session';
import { Button } from '../../components/Button';
import { Field } from '../../components/Field';
import { Notice } from '../../components/Notice';
import { pl } from '../../i18n/pl';
import { formText } from '../../pages/formText';
import styles from './Settings.module.css';

const t = pl.mfa;

/** Two-step verification (ADR 0039): set up, recovery codes, turn off. Secrets live in component state only. */
export function MfaSection() {
  const status = useQuery(mfaStatusQuery());
  const queryClient = useQueryClient();
  const [setup, setSetup] = useState<{ sharedKey: string; authenticatorUri: string } | null>(null);
  const [codes, setCodes] = useState<string[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  function submit(action: (form: FormData) => Promise<void>) {
    return (e: FormEvent<HTMLFormElement>) => {
      e.preventDefault();
      const element = e.currentTarget;
      const form = new FormData(element);
      setError(null);
      setBusy(true);
      void action(form)
        .then(() => element.reset())
        .catch((err: unknown) => setError(describeError(err)))
        .finally(() => setBusy(false));
    };
  }

  const startSetup = submit(async (form) => {
    const res = await api.POST('/api/me/mfa/setup', { body: { password: formText(form, 'password') } });
    if (res.error !== undefined || !res.data) throw toApiError(res.error, res.response);
    setSetup(res.data);
  });

  const enable = submit(async (form) => {
    const res = await api.POST('/api/me/mfa/enable', { body: { code: formText(form, 'code').trim() } });
    if (res.error !== undefined || !res.data) throw toApiError(res.error, res.response);
    setSetup(null);
    setCodes(res.data.recoveryCodes);
    // The server replaced the security stamp: take a token that carries the second factor.
    await refreshSession();
    await queryClient.invalidateQueries({ queryKey: mfaStatusQuery().queryKey });
  });

  const regenerate = submit(async (form) => {
    const res = await api.POST('/api/me/mfa/recovery-codes', {
      body: { code: formText(form, 'code').trim() },
    });
    if (res.error !== undefined || !res.data) throw toApiError(res.error, res.response);
    setCodes(res.data.recoveryCodes);
    await queryClient.invalidateQueries({ queryKey: mfaStatusQuery().queryKey });
  });

  const disable = submit(async (form) => {
    const res = await api.POST('/api/me/mfa/disable', {
      body: { password: formText(form, 'password'), code: formText(form, 'code').trim() },
    });
    if (res.error !== undefined) throw toApiError(res.error, res.response);
    setCodes(null);
    await refreshSession();
    await queryClient.invalidateQueries({ queryKey: mfaStatusQuery().queryKey });
  });

  const data = status.data;
  return (
    <section aria-labelledby="set-mfa" className={styles.card}>
      <h2 id="set-mfa">{t.title}</h2>
      <p>{t.body}</p>
      {status.isError ? <Notice>{describeError(status.error)}</Notice> : null}
      {error ? <Notice>{error}</Notice> : null}
      {codes ? (
        <div>
          <Notice tone="info">{t.codesIntro}</Notice>
          <ul aria-label={t.codesLabel}>
            {codes.map((code) => (
              <li key={code}>
                <code>{code}</code>
              </li>
            ))}
          </ul>
        </div>
      ) : null}
      {!data ? null : !data.enabled ? (
        <>
          {data.required ? <Notice tone="info">{t.adminRequired}</Notice> : null}
          {setup ? (
            <form noValidate onSubmit={enable}>
              <p>{t.scan}</p>
              <p>
                <code>{setup.sharedKey}</code>
              </p>
              <p>
                <a href={setup.authenticatorUri}>{t.openApp}</a>
              </p>
              <Field
                label={t.code}
                name="code"
                autoComplete="one-time-code"
                inputMode="numeric"
                maxLength={32}
              />
              <Button type="submit" disabled={busy}>
                {t.enable}
              </Button>
            </form>
          ) : (
            <form noValidate onSubmit={startSetup}>
              <Field label={t.password} name="password" type="password" autoComplete="current-password" />
              <Button type="submit" variant="secondary" disabled={busy}>
                {t.start}
              </Button>
            </form>
          )}
        </>
      ) : (
        <>
          <p>{t.enabled(data.recoveryCodesLeft)}</p>
          {data.required && !data.sessionVerified ? <Notice tone="info">{t.signInAgain}</Notice> : null}
          <form noValidate onSubmit={regenerate}>
            <h3>{t.regenerateTitle}</h3>
            <Field
              label={t.code}
              name="code"
              autoComplete="one-time-code"
              inputMode="numeric"
              maxLength={32}
            />
            <Button type="submit" variant="secondary" disabled={busy}>
              {t.regenerate}
            </Button>
          </form>
          {data.required ? null : (
            <form noValidate onSubmit={disable}>
              <h3 className={styles.dangerTitle}>{t.disableTitle}</h3>
              <Field label={t.password} name="password" type="password" autoComplete="current-password" />
              <Field
                label={t.code}
                name="code"
                autoComplete="one-time-code"
                inputMode="numeric"
                maxLength={32}
              />
              <Button type="submit" variant="secondary" className={styles.danger} disabled={busy}>
                {t.disable}
              </Button>
            </form>
          )}
        </>
      )}
    </section>
  );
}
