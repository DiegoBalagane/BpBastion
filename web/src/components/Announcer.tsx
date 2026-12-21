import { createContext, use, useCallback, useMemo, useRef, useState, type ReactNode } from 'react';
import { pl } from '../i18n/pl';
import styles from './Announcer.module.css';

type Tone = 'success' | 'error' | 'info';

interface Toast {
  id: number;
  text: string;
  tone: Tone;
}

interface AnnouncerValue {
  /** Shows a visible message and announces it to assistive technology (polite for success/info, assertive for errors). */
  announce: (text: string, tone?: Tone) => void;
}

const AnnouncerContext = createContext<AnnouncerValue | null>(null);

const SUCCESS_MS = 7000;
const GLYPH: Record<Tone, string> = { success: '✓', error: '⚠', info: 'ℹ' };

/**
 * App-wide results of async work. The visible toast IS the live region (two always-mounted containers), so what a
 * sighted user reads and what a screen reader hears cannot diverge. Errors never time out (WCAG 2.2.1); successes
 * disappear after a few seconds and can be dismissed earlier.
 */
export function AnnouncerProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const nextId = useRef(1);

  const dismiss = useCallback((id: number) => setToasts((all) => all.filter((t) => t.id !== id)), []);

  const announce = useCallback(
    (text: string, tone: Tone = 'success') => {
      const id = nextId.current++;
      setToasts((all) => [...all.slice(-3), { id, text, tone }]);
      if (tone !== 'error') window.setTimeout(() => dismiss(id), SUCCESS_MS);
    },
    [dismiss],
  );

  const value = useMemo(() => ({ announce }), [announce]);
  const polite = toasts.filter((t) => t.tone !== 'error');
  const assertive = toasts.filter((t) => t.tone === 'error');

  return (
    <AnnouncerContext value={value}>
      {children}
      <div className={styles.region} role="region" aria-label={pl.common.notifications}>
        <ToastList role="status" toasts={polite} onDismiss={dismiss} />
        <ToastList role="alert" toasts={assertive} onDismiss={dismiss} />
      </div>
    </AnnouncerContext>
  );
}

function ToastList({
  role,
  toasts,
  onDismiss,
}: {
  role: 'status' | 'alert';
  toasts: Toast[];
  onDismiss: (id: number) => void;
}) {
  return (
    <div role={role} aria-atomic="false" className={styles.list}>
      {toasts.map((t) => (
        <div key={t.id} className={`${styles.toast} ${styles[t.tone]}`}>
          <span aria-hidden="true" className={styles.icon}>
            {GLYPH[t.tone]}
          </span>
          <p className={styles.text}>{t.text}</p>
          <button type="button" className={styles.close} onClick={() => onDismiss(t.id)}>
            <span aria-hidden="true">×</span>
            <span className={styles.sr}>{pl.common.dismiss}</span>
          </button>
        </div>
      ))}
    </div>
  );
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAnnounce(): AnnouncerValue['announce'] {
  const ctx = use(AnnouncerContext);
  if (!ctx) throw new Error('useAnnounce must be used inside AnnouncerProvider');
  return ctx.announce;
}
