import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { pl } from '../i18n/pl';
import { consentPl } from '../i18n/privacy';
import * as fx from '../test/fixtures';
import { renderApp, signedOut } from '../test/render';
import { server } from '../test/server';

const t = pl.auth;
const problemJson = { headers: { 'content-type': 'application/problem+json' } };
const problem = (status: number, code: string) =>
  HttpResponse.json(fx.problem(status, code), { status, ...problemJson });

describe('Registration', () => {
  it('asks the user to check the mailbox instead of signing in', async () => {
    signedOut();
    let logins = 0;
    server.use(
      http.post('/api/auth/register', () => new HttpResponse(null, { status: 202 })),
      http.post('/api/auth/login', () => (logins++, new HttpResponse(null, { status: 500 }))),
    );
    const user = userEvent.setup();
    renderApp('/rejestracja');
    await user.type(await screen.findByLabelText(t.displayName), 'Anna');
    await user.type(screen.getByLabelText(t.email), 'anna@example.test');
    await user.type(screen.getByLabelText(t.password), 'a-long-valid-password');
    await user.click(screen.getByRole('checkbox', { name: consentPl.checkbox }));
    await user.click(screen.getByRole('button', { name: t.submitRegister }));

    expect(await screen.findByText(t.registered)).toBeVisible();
    expect(logins).toBe(0);
  });

  it('says registration is closed when the server does', async () => {
    signedOut();
    server.use(http.get('/api/auth/config', () => HttpResponse.json({ registrationEnabled: false })));
    renderApp('/rejestracja');
    expect(await screen.findByText(t.registrationClosed)).toBeVisible();
    expect(screen.queryByLabelText(t.email)).not.toBeInTheDocument();
  });
});

describe('Demo notice', () => {
  it('is shown when the server says the stack is a public demo', async () => {
    signedOut();
    server.use(
      http.get('/api/auth/config', () => HttpResponse.json({ registrationEnabled: false, demoNotice: true })),
    );
    renderApp('/logowanie');
    expect(await screen.findByText(pl.demoNotice)).toBeVisible();
  });

  it('is absent otherwise', async () => {
    signedOut();
    renderApp('/logowanie');
    await screen.findByLabelText(t.email);
    expect(screen.queryByText(pl.demoNotice)).not.toBeInTheDocument();
  });
});

describe('Two-step sign-in', () => {
  it('asks for the code only after the server does, then sends it', async () => {
    signedOut();
    const codes: unknown[] = [];
    server.use(
      http.post('/api/auth/login', async ({ request }) => {
        const body = (await request.json()) as { mfaCode: string | null };
        codes.push(body.mfaCode);
        return problem(401, body.mfaCode ? 'auth.invalid_mfa_code' : 'auth.mfa_required');
      }),
    );
    const user = userEvent.setup();
    renderApp('/logowanie');
    await user.type(await screen.findByLabelText(t.email), 'anna@example.test');
    await user.type(screen.getByLabelText(t.password), 'a-long-valid-password');
    await user.click(screen.getByRole('button', { name: t.submitLogin }));
    await user.type(await screen.findByLabelText(t.mfaCode), '123456');
    await user.click(screen.getByRole('button', { name: t.submitLogin }));

    expect(await screen.findByText(pl.errors.byCode['auth.invalid_mfa_code'] ?? '')).toBeVisible();
    expect(codes).toEqual([null, '123456']);
  });
});

describe('Links from e-mails', () => {
  it('sends the token from the fragment with the new password', async () => {
    signedOut();
    let body: unknown;
    server.use(
      http.post('/api/auth/reset-password', async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/nowe-haslo#token=abc123');
    await user.type(await screen.findByLabelText(pl.account.newPassword), 'another-long-passphrase');
    await user.click(screen.getByRole('button', { name: pl.account.resetSubmit }));

    expect(await screen.findByText(pl.account.resetDone)).toBeVisible();
    expect(body).toEqual({ token: 'abc123', password: 'another-long-passphrase' });
  });

  it('explains a used or expired link', async () => {
    signedOut();
    server.use(http.post('/api/auth/confirm-email', () => problem(400, 'account.invalid_token')));
    const user = userEvent.setup();
    renderApp('/potwierdz-email#token=old');
    await user.type(await screen.findByLabelText(t.password), 'a-long-valid-password');
    await user.click(screen.getByRole('button', { name: pl.account.confirmSubmit }));

    expect(await screen.findByText(pl.errors.byCode['account.invalid_token'] ?? '')).toBeVisible();
  });

  it('gives the same answer for any address when a reset is requested', async () => {
    signedOut();
    server.use(http.post('/api/auth/forgot-password', () => new HttpResponse(null, { status: 202 })));
    const user = userEvent.setup();
    renderApp('/zapomniane-haslo');
    await user.type(await screen.findByLabelText(t.email), 'nobody@example.test');
    await user.click(screen.getByRole('button', { name: pl.account.sendLink }));

    expect(await screen.findByText(pl.account.linkSent)).toBeVisible();
  });
});
