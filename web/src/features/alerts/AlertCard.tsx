import { memo } from 'react';
import { describeError } from '../../api/problem';
import { useAcknowledgeAlert, type AlertSeverity, type AlertView } from '../../api/queries';
import { Button } from '../../components/Button';
import { useAnnounce } from '../../components/Announcer';
import { pl } from '../../i18n/pl';
import { formatDateYear, formatInstant } from '../../lib/dates';
import type { StatusKind } from '../../lib/classification';
import { STATUS_GLYPH } from '../../lib/statusGlyph';
import badge from '../../components/StatusBadge.module.css';
import { alertTitle, detectorName } from './labels';
import styles from './Alerts.module.css';

const t = pl.alerts;
const nf = new Intl.NumberFormat('pl-PL', { maximumFractionDigits: 2 });
/** Tiny non-zero values (p-values, scores) must not collapse to "0". */
const nfSmall = new Intl.NumberFormat('pl-PL', { maximumSignificantDigits: 2 });
const formatEvidence = (v: number) => (v !== 0 && Math.abs(v) < 0.01 ? nfSmall.format(v) : nf.format(v));

/** Alert severities reuse the status shapes of DESIGN.md: ● info, ▲ warning, ■ needs attention. */
const SEVERITY_KIND: Record<AlertSeverity, StatusKind> = {
  info: 'normal',
  warning: 'borderline',
  critical: 'critical',
};

export function SeverityBadge({ severity }: { severity: AlertSeverity }) {
  const kind = SEVERITY_KIND[severity];
  return (
    <span className={`${badge.badge} ${badge[kind]}`}>
      <span aria-hidden="true">{STATUS_GLYPH[kind]}</span>
      {t.severity[severity]}
    </span>
  );
}

interface Props {
  alert: AlertView;
  timeZone: string;
  onAcknowledged: () => void;
}

export const AlertCard = memo(function AlertCard({ alert, timeZone, onAcknowledged }: Props) {
  const announce = useAnnounce();
  const ack = useAcknowledgeAlert();
  const title = alertTitle(alert);
  const evidence = Object.entries(alert.evidence)
    .map(([key, value]) => ({ key, label: t.evidenceLabels[key] ?? key, value }))
    .sort((a, b) => a.label.localeCompare(b.label, 'pl'));
  const sameDay = alert.windowFrom === alert.windowTo;
  const open = alert.status === 'open';

  const acknowledge = () =>
    ack.mutate(alert.id, {
      onSuccess: () => {
        announce(t.acknowledged);
        onAcknowledged();
      },
      onError: (e) => announce(`${t.acknowledgeFailed} ${describeError(e)}`, 'error'),
    });

  return (
    <li className={`${styles.card} ${alert.severity === 'critical' ? styles.cardCritical : ''}`}>
      <article aria-labelledby={`alert-${alert.id}`}>
        <header className={styles.cardHead}>
          <h3 id={`alert-${alert.id}`}>{title}</h3>
          <div className={styles.badges}>
            <SeverityBadge severity={alert.severity} />
            {!open ? (
              <span className={styles.statusTag}>
                <span aria-hidden="true">{alert.status === 'acknowledged' ? '✓' : '—'} </span>
                {t.status[alert.status]}
              </span>
            ) : null}
          </div>
        </header>

        <p className={styles.explanation}>{alert.explanation}</p>

        <dl className={styles.meta}>
          <div>
            <dt>{t.detectedAt}</dt>
            <dd>{formatInstant(alert.createdAtUtc, timeZone)}</dd>
          </div>
          <div>
            <dt>{t.window}</dt>
            <dd>
              {sameDay
                ? formatDateYear(alert.windowFrom)
                : t.windowRange(formatDateYear(alert.windowFrom), formatDateYear(alert.windowTo))}
            </dd>
          </div>
          <div>
            <dt>{t.detector}</dt>
            <dd>
              {detectorName(alert.detectorId)} <code className={styles.code}>{alert.detectorId}</code>
            </dd>
          </div>
          {alert.acknowledgedAtUtc ? (
            <div>
              <dt>{t.status.acknowledged}</dt>
              <dd>{formatInstant(alert.acknowledgedAtUtc, timeZone)}</dd>
            </div>
          ) : null}
        </dl>

        <details className={styles.details}>
          <summary>{t.evidenceSummary(evidence.length)}</summary>
          {evidence.length === 0 ? (
            <p className={styles.muted}>{t.evidenceEmpty}</p>
          ) : (
            <>
              <p className={styles.muted}>{t.evidence}</p>
              <dl className={styles.evidence}>
                {evidence.map((e) => (
                  <div key={e.key}>
                    <dt>{e.label}</dt>
                    <dd>{formatEvidence(e.value)}</dd>
                  </div>
                ))}
              </dl>
            </>
          )}
        </details>

        {open ? (
          <div className={styles.actions}>
            <Button
              variant="secondary"
              onClick={acknowledge}
              disabled={ack.isPending}
              aria-label={t.acknowledgeFor(title)}
            >
              {ack.isPending ? t.acknowledging : t.acknowledge}
            </Button>
          </div>
        ) : null}
      </article>
    </li>
  );
});
