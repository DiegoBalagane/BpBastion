import { useState, type FormEvent } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useAuth } from '../../auth/AuthContext';
import { ApiError, describeError } from '../../api/problem';
import { downloadMyData, useDeleteAccount } from '../../api/queries';
import { useAnnounce } from '../../components/Announcer';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { Field } from '../../components/Field';
import { Notice } from '../../components/Notice';
import { pl } from '../../i18n/pl';
import styles from './Settings.module.css';

const t = pl.settings;

export function DataSection() {
  const announce = useAnnounce();
  const [dialogOpen, setDialogOpen] = useState(false);
  const exportData = useMutation({
    mutationFn: downloadMyData,
    onSuccess: () => announce(t.export.done),
    onError: (e) => announce(`${t.export.failed} ${describeError(e)}`, 'error'),
  });

  return (
    <section aria-labelledby="set-data" className={styles.card}>
      <h2 id="set-data">{t.sections.data}</h2>

      <h3>{t.export.title}</h3>
      <p>{t.export.body}</p>
      <Button variant="secondary" onClick={() => exportData.mutate()} disabled={exportData.isPending}>
        {exportData.isPending ? t.export.working : t.export.button}
      </Button>

      <h3 className={styles.dangerTitle}>{t.delete.title}</h3>
      <p>{t.delete.body}</p>
      <Button variant="secondary" className={styles.danger} onClick={() => setDialogOpen(true)}>
        {t.delete.open}
      </Button>

      <Dialog open={dialogOpen} title={t.delete.dialogTitle} onClose={() => setDialogOpen(false)}>
        <DeleteForm onCancel={() => setDialogOpen(false)} />
      </Dialog>
    </section>
  );
}

/** Lives inside the dialog, so the typed password is dropped the moment the dialog closes. */
function DeleteForm({ onCancel }: { onCancel: () => void }) {
  const [password, setPassword] = useState('');
  const [fieldError, setFieldError] = useState<string | undefined>();
  const [serverError, setServerError] = useState<string | null>(null);
  const del = useDeleteAccount();
  const { signOut } = useAuth();
  const announce = useAnnounce();

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setServerError(null);
    if (!password) {
      setFieldError(t.delete.passwordRequired);
      return;
    }
    setFieldError(undefined);
    del.mutate(password, {
      onSuccess: () => {
        announce(t.delete.done);
        void signOut(); // the account is gone: drop the session, caches and redirect to login
      },
      onError: (err) => {
        setServerError(
          err instanceof ApiError && err.status === 401
            ? t.delete.wrongPassword
            : `${t.delete.failed} ${describeError(err)}`,
        );
      },
    });
  };

  return (
    <form noValidate onSubmit={submit}>
      <p>{t.delete.dialogBody}</p>
      <Field
        label={t.delete.password}
        type="password"
        value={password}
        onChange={(e) => setPassword(e.target.value)}
        error={fieldError}
        autoComplete="current-password"
      />
      {serverError ? <Notice tone="error">{serverError}</Notice> : null}
      <div className={styles.dialogActions}>
        <Button variant="secondary" onClick={onCancel} disabled={del.isPending}>
          {pl.common.cancel}
        </Button>
        <Button type="submit" className={styles.dangerSolid} disabled={del.isPending}>
          {del.isPending ? t.delete.deleting : t.delete.confirm}
        </Button>
      </div>
    </form>
  );
}
