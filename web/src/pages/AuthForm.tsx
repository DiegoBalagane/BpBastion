import { useRef, useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router';
import { api } from '../api/client';
import { describeError, toApiError } from '../api/problem';
import { startSession } from '../auth/session';
import { Button } from '../components/Button';
import { Field } from '../components/Field';
import { Notice } from '../components/Notice';
import { pl } from '../i18n/pl';
import styles from './Pages.module.css';

type Mode = 'login' | 'register';

interface FieldErrors {
  email?: string;
  password?: string;
  displayName?: string;
}

function text(form: FormData, name: string): string {
  const v = form.get(name);
  return typeof v === 'string' ? v : '';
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

  async function onSubmit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    const email = text(form, 'email').trim();
    const password = text(form, 'password');
    const displayName = text(form, 'displayName').trim();

    const next: FieldErrors = {};
    if (!email) next.email = t.required;
    if (!password) next.password = t.required;
    if (isRegister && !displayName) next.displayName = t.required;
    setErrors(next);
    setFormError(null);
    if (Object.keys(next).length > 0) {
      setFormError(t.errorSummary);
      queueMicrotask(() => summaryRef.current?.focus());
      return;
    }

    setBusy(true);
    try {
      if (isRegister) {
        const reg = await api.POST('/api/auth/register', { body: { email, displayName, password } });
        if (reg.error !== undefined) throw toApiError(reg.error, reg.response);
      }
      const login = await api.POST('/api/auth/login', { body: { email, password } });
      if (login.error !== undefined || !login.data) throw toApiError(login.error, login.response);
      startSession(login.data);
      const from = (location.state as { from?: string } | null)?.from;
      void navigate(from && from.startsWith('/') && !from.startsWith('//') ? from : '/', {
        replace: true,
      });
    } catch (err) {
      setFormError(describeError(err));
      queueMicrotask(() => summaryRef.current?.focus());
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
          <Button type="submit" block disabled={busy}>
            {busy ? t.submitting : isRegister ? t.submitRegister : t.submitLogin}
          </Button>
        </form>
      </div>
      <p className={styles.switch}>
        {isRegister ? t.haveAccount : t.noAccount}{' '}
        <Link to={isRegister ? '/logowanie' : '/rejestracja'}>
          {isRegister ? t.submitLogin : t.submitRegister}
        </Link>
      </p>
    </section>
  );
}
