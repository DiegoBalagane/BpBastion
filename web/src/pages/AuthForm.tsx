import { useRef, useState, type FormEvent } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link, useLocation, useNavigate } from 'react-router';
import { api } from '../api/client';
import { ApiError, describeError, toApiError } from '../api/problem';
import { authConfigQuery } from '../api/queries';
import { safeReturnPath } from '../auth/returnPath';
import { startSession } from '../auth/session';
import { Button } from '../components/Button';
import { Field } from '../components/Field';
import { Notice } from '../components/Notice';
import { ConsentCheckbox } from '../features/consent/ConsentCheckbox';
import { consentPl } from '../i18n/privacy';
import { CONSENT_VERSION } from '../lib/consent';
import { pl } from '../i18n/pl';
import { formText } from './formText';
import styles from './Pages.module.css';

type Mode = 'login' | 'register';

interface FieldErrors {
  email?: string;
  password?: string;
  displayName?: string;
  mfaCode?: string;
  consent?: string;
}

/** Shared login/register form: client-side required checks, server problems mapped to friendly Polish text. */
export function AuthForm({ mode }: { mode: Mode }) {
  const isRegister = mode === 'register';
  const t = pl.auth;
  const navigate = useNavigate();
  const location = useLocation();
  const summaryRef = useRef<HTMLDivElement>(null);
  const [busy, setBusy] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [needsCode, setNeedsCode] = useState(false);
  const [registered, setRegistered] = useState(false);
  const [consented, setConsented] = useState(false);
  // Only a definite "false" closes registration: a failed lookup leaves the server to decide.
  const closed = useQuery(authConfigQuery()).data?.registrationEnabled === false;

  function showSummary(message: string) {
    setFormError(message);
    queueMicrotask(() => summaryRef.current?.focus());
  }

  async function onSubmit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    const email = formText(form, 'email').trim();
    const password = formText(form, 'password');
    const displayName = formText(form, 'displayName').trim();
    const mfaCode = formText(form, 'mfaCode').trim();

    const next: FieldErrors = {};
    if (!email) next.email = t.required;
    if (!password) next.password = t.required;
    if (isRegister && !displayName) next.displayName = t.required;
    if (isRegister && !consented) next.consent = consentPl.required;
    if (needsCode && !mfaCode) next.mfaCode = t.required;
    setErrors(next);
    setFormError(null);
    if (Object.keys(next).length > 0) {
      showSummary(t.errorSummary);
      return;
    }

    setBusy(true);
    try {
      if (isRegister) {
        const reg = await api.POST('/api/auth/register', {
          body: { email, displayName, password, healthConsentVersion: CONSENT_VERSION },
        });
        if (reg.error !== undefined) throw toApiError(reg.error, reg.response);
        setRegistered(true);
        return;
      }
      const login = await api.POST('/api/auth/login', {
        body: { email, password, mfaCode: needsCode ? mfaCode : null },
      });
      if (login.error !== undefined || !login.data) throw toApiError(login.error, login.response);
      startSession(login.data);
      const from = (location.state as { from?: string } | null)?.from;
      void navigate(safeReturnPath(from), { replace: true });
    } catch (err) {
      if (err instanceof ApiError && err.code === 'auth.mfa_required') setNeedsCode(true);
      showSummary(describeError(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className={styles.auth}>
      <h1>{isRegister ? t.registerTitle : t.loginTitle}</h1>
      <p>{isRegister ? t.registerLead : t.loginLead}</p>
      <div className={styles.card}>
        {formError ? (
          <Notice ref={summaryRef} tabIndex={-1}>
            {formError}
          </Notice>
        ) : null}
        {registered ? (
          <Notice tone="info">{t.registered}</Notice>
        ) : isRegister && closed ? (
          <Notice tone="info">{t.registrationClosed}</Notice>
        ) : (
          <form onSubmit={(e) => void onSubmit(e)} noValidate>
            {isRegister ? (
              <Field
                label={t.displayName}
                name="displayName"
                autoComplete="given-name"
                maxLength={80}
                error={errors.displayName}
              />
            ) : null}
            <Field
              label={t.email}
              name="email"
              type="email"
              autoComplete="email"
              inputMode="email"
              maxLength={254}
              error={errors.email}
            />
            <Field
              label={t.password}
              name="password"
              type="password"
              autoComplete={isRegister ? 'new-password' : 'current-password'}
              maxLength={128}
              {...(isRegister ? { hint: t.passwordHint } : {})}
              error={errors.password}
            />
            {needsCode ? (
              <Field
                label={t.mfaCode}
                hint={t.mfaCodeHint}
                name="mfaCode"
                autoComplete="one-time-code"
                maxLength={32}
                error={errors.mfaCode}
              />
            ) : null}
            {isRegister ? (
              <ConsentCheckbox checked={consented} onChange={setConsented} error={errors.consent} />
            ) : null}
            <Button type="submit" block disabled={busy}>
              {busy ? t.submitting : isRegister ? t.submitRegister : t.submitLogin}
            </Button>
          </form>
        )}
      </div>
      {!isRegister ? (
        <p className={styles.switch}>
          <Link to="/zapomniane-haslo">{t.forgotPassword}</Link>
        </p>
      ) : null}
      {!isRegister || registered ? (
        <p className={styles.switch}>
          <Link to="/wyslij-potwierdzenie">{t.resendConfirmation}</Link>
        </p>
      ) : null}
      {isRegister || !closed ? (
        <p className={styles.switch}>
          {isRegister ? t.haveAccount : t.noAccount}{' '}
          <Link to={isRegister ? '/logowanie' : '/rejestracja'}>
            {isRegister ? t.submitLogin : t.submitRegister}
          </Link>
        </p>
      ) : null}
    </section>
  );
}
