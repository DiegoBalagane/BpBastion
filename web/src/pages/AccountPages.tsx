import { useState, type FormEvent, type ReactNode } from 'react';
import { Link, useLocation } from 'react-router';
import { api } from '../api/client';
import { describeError, toApiError } from '../api/problem';
import { refreshSession } from '../auth/session';
import { Button } from '../components/Button';
import { Field } from '../components/Field';
import { Notice } from '../components/Notice';
import { pl } from '../i18n/pl';
import { formText } from './formText';
import styles from './Pages.module.css';

const t = pl.account;

/** One field, one button, one outcome: the shape of every screen reached from an account e-mail or leading to one. */
function AccountCard({
  title,
  lead,
  submit,
  done,
  field,
  send,
}: {
  title: string;
  lead: string;
  submit: string;
  done: string;
  field: ReactNode;
  send: (form: FormData) => Promise<void>;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [finished, setFinished] = useState(false);

  async function onSubmit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      await send(new FormData(e.currentTarget));
      setFinished(true);
    } catch (err) {
      setError(describeError(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className={styles.auth}>
      <h1>{title}</h1>
      <p>{lead}</p>
      <div className={styles.card}>
        {error ? <Notice>{error}</Notice> : null}
        {finished ? (
          <Notice tone="info">{done}</Notice>
        ) : (
          <form onSubmit={(e) => void onSubmit(e)} noValidate>
            {field}
            <Button type="submit" block disabled={busy}>
              {busy ? pl.auth.submitting : submit}
            </Button>
          </form>
        )}
      </div>
      <p className={styles.switch}>
        <Link to="/logowanie">{t.toLogin}</Link>
      </p>
    </section>
  );
}

/** The token travels in the URL fragment, which the browser never sends to a server. */
function useLinkToken(): string {
  const { hash } = useLocation();
  return new URLSearchParams(hash.slice(1)).get('token') ?? '';
}

const emailField = (
  <Field label={pl.auth.email} name="email" type="email" autoComplete="email" maxLength={254} />
);

export function ForgotPasswordPage() {
  return (
    <AccountCard
      title={t.forgotTitle}
      lead={t.forgotLead}
      submit={t.sendLink}
      done={t.linkSent}
      field={emailField}
      send={async (form) => {
        const res = await api.POST('/api/auth/forgot-password', {
          body: { email: formText(form, 'email').trim() },
        });
        if (!res.response.ok) throw toApiError(res.error, res.response);
      }}
    />
  );
}

export function ResendConfirmationPage() {
  return (
    <AccountCard
      title={t.resendTitle}
      lead={t.resendLead}
      submit={t.sendLink}
      done={t.linkSent}
      field={emailField}
      send={async (form) => {
        const res = await api.POST('/api/auth/resend-confirmation', {
          body: { email: formText(form, 'email').trim() },
        });
        if (!res.response.ok) throw toApiError(res.error, res.response);
      }}
    />
  );
}

export function ConfirmEmailPage() {
  const token = useLinkToken();
  return (
    <AccountCard
      title={t.confirmTitle}
      lead={t.confirmLead}
      submit={t.confirmSubmit}
      done={t.confirmDone}
      field={
        <Field
          label={pl.auth.password}
          name="password"
          type="password"
          autoComplete="current-password"
          maxLength={128}
        />
      }
      send={async (form) => {
        const res = await api.POST('/api/auth/confirm-email', {
          body: { token, password: formText(form, 'password') },
        });
        if (!res.response.ok) throw toApiError(res.error, res.response);
        // A confirmed address change ends every session; this notices it straight away.
        await refreshSession();
      }}
    />
  );
}

export function ResetPasswordPage() {
  const token = useLinkToken();
  return (
    <AccountCard
      title={t.resetTitle}
      lead={t.resetLead}
      submit={t.resetSubmit}
      done={t.resetDone}
      field={
        <Field
          label={t.newPassword}
          hint={pl.auth.passwordHint}
          name="password"
          type="password"
          autoComplete="new-password"
          maxLength={128}
        />
      }
      send={async (form) => {
        const res = await api.POST('/api/auth/reset-password', {
          body: { token, password: formText(form, 'password') },
        });
        if (!res.response.ok) throw toApiError(res.error, res.response);
        await refreshSession();
      }}
    />
  );
}
