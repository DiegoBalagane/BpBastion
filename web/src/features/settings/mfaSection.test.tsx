import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { pl } from '../../i18n/pl';
import * as fx from '../../test/fixtures';
import { renderApp, signedIn } from '../../test/render';
import { server } from '../../test/server';

const t = pl.mfa;

describe('Two-step verification settings', () => {
  it('sets it up and shows the recovery codes once', async () => {
    signedIn();
    server.use(
      http.post('/api/me/mfa/setup', () =>
        HttpResponse.json({ sharedKey: 'ABCDEF', authenticatorUri: 'otpauth://totp/x?secret=ABCDEF' }),
      ),
      http.post('/api/me/mfa/enable', () => HttpResponse.json({ recoveryCodes: ['AAAAA-BBBBB'] })),
    );
    const user = userEvent.setup();
    renderApp('/ustawienia');
    await user.type(await screen.findByLabelText(t.password), 'a-long-valid-password');
    await user.click(screen.getByRole('button', { name: t.start }));
    expect(await screen.findByText('ABCDEF')).toBeVisible();
    await user.type(screen.getByLabelText(t.code), '123456');
    await user.click(screen.getByRole('button', { name: t.enable }));

    expect(await screen.findByText('AAAAA-BBBBB')).toBeVisible();
  });

  it('gives an administrator no way to turn it off', async () => {
    signedIn();
    server.use(
      http.get('/api/me/mfa', () =>
        HttpResponse.json(
          fx.mfaStatus({ enabled: true, required: true, sessionVerified: true, recoveryCodesLeft: 9 }),
        ),
      ),
    );
    renderApp('/ustawienia');
    expect(await screen.findByText(t.enabled(9))).toBeVisible();
    expect(screen.queryByRole('button', { name: t.disable })).not.toBeInTheDocument();
  });
});
