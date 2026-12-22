import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { pl } from '../../i18n/pl';
import * as fx from '../../test/fixtures';
import { renderApp, signedIn } from '../../test/render';
import { server } from '../../test/server';

const t = pl.settings;

beforeEach(() => {
  signedIn();
  // jsdom has no modal dialogs: the open flag is all the component relies on.
  HTMLDialogElement.prototype.showModal = function () {
    this.open = true;
  };
  HTMLDialogElement.prototype.close = function () {
    this.open = false;
  };
});

async function openDeleteDialog() {
  const user = userEvent.setup();
  renderApp('/ustawienia');
  await user.click(await screen.findByRole('button', { name: t.delete.open }));
  return { user, dialog: within(await screen.findByRole('dialog', { name: t.delete.dialogTitle })) };
}

describe('Settings: delete account', () => {
  it('asks for the password before calling the API', async () => {
    let calls = 0;
    server.use(
      http.delete('/api/me', () => {
        calls++;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { user, dialog } = await openDeleteDialog();

    await user.click(dialog.getByRole('button', { name: t.delete.confirm }));

    expect(await dialog.findByText(t.delete.passwordRequired)).toBeVisible();
    expect(calls).toBe(0);
  });

  it('keeps the account and the dialog when the password is wrong', async () => {
    server.use(
      http.delete('/api/me', () =>
        HttpResponse.json(fx.problem(401, 'auth.invalid_credentials'), { status: 401 }),
      ),
    );
    const { user, dialog } = await openDeleteDialog();

    await user.type(dialog.getByLabelText(t.delete.password), 'wrong');
    await user.click(dialog.getByRole('button', { name: t.delete.confirm }));

    expect(await dialog.findByText(t.delete.wrongPassword)).toBeVisible();
    expect(screen.getByRole('heading', { name: t.sections.data })).toBeInTheDocument();
  });

  it('sends the typed password, then ends the session', async () => {
    let body: unknown;
    let loggedOut = false;
    server.use(
      http.delete('/api/me', async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
      http.post('/api/auth/logout', () => {
        loggedOut = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { user, dialog } = await openDeleteDialog();

    await user.type(dialog.getByLabelText(t.delete.password), 'my-password');
    await user.click(dialog.getByRole('button', { name: t.delete.confirm }));

    expect(await screen.findByRole('button', { name: pl.auth.submitLogin })).toBeVisible();
    expect(body).toEqual({ password: 'my-password' });
    expect(loggedOut).toBe(true);
  });

  it('forgets the typed password when the dialog is cancelled', async () => {
    const { user, dialog } = await openDeleteDialog();
    await user.type(dialog.getByLabelText(t.delete.password), 'secret');
    await user.click(dialog.getByRole('button', { name: pl.common.cancel }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    await user.click(screen.getByRole('button', { name: t.delete.open }));

    const reopened = within(await screen.findByRole('dialog', { name: t.delete.dialogTitle }));
    expect(reopened.getByLabelText(t.delete.password)).toHaveValue('');
  });
});

describe('Settings: data export', () => {
  it('downloads the export with the bearer header and confirms', async () => {
    let auth: string | null = null;
    server.use(
      http.get('/api/me/export', ({ request }) => {
        auth = request.headers.get('authorization');
        return HttpResponse.json({ readings: [] });
      }),
    );
    const createObjectURL = vi.fn(() => 'blob:test');
    URL.createObjectURL = createObjectURL;
    URL.revokeObjectURL = vi.fn();
    const user = userEvent.setup();
    renderApp('/ustawienia');

    await user.click(await screen.findByRole('button', { name: t.export.button }));

    expect(await screen.findByText(t.export.done)).toBeVisible();
    expect(auth).toBe('Bearer test-token');
    expect(createObjectURL).toHaveBeenCalledOnce();
  });

  it('says so when the export fails', async () => {
    server.use(http.get('/api/me/export', () => HttpResponse.json(fx.problem(429), { status: 429 })));
    const user = userEvent.setup();
    renderApp('/ustawienia');

    await user.click(await screen.findByRole('button', { name: t.export.button }));

    expect(await screen.findByText(`${t.export.failed} ${pl.errors.byStatus[429]}`)).toBeVisible();
  });
});
