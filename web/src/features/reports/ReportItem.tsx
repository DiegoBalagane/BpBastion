import { memo } from 'react';
import { useMutation } from '@tanstack/react-query';
import { describeError } from '../../api/problem';
import { downloadReportFile, type ReportStatus, type ReportView } from '../../api/queries';
import { useAnnounce } from '../../components/Announcer';
import { Button } from '../../components/Button';
import { pl } from '../../i18n/pl';
import { formatInstant } from '../../lib/dates';
import badge from '../../components/StatusBadge.module.css';
import { failureText, periodLabel } from './format';
import styles from './Reports.module.css';

const t = pl.reports;

const GLYPH: Record<ReportStatus, string> = {
  requested: '○',
  collecting: '◷',
  rendering: '◷',
  delivering: '◷',
  completed: '✓',
  failed: '■',
};
const TONE: Record<ReportStatus, 'normal' | 'borderline' | 'critical'> = {
  requested: 'borderline',
  collecting: 'borderline',
  rendering: 'borderline',
  delivering: 'borderline',
  completed: 'normal',
  failed: 'critical',
};

export const ReportItem = memo(function ReportItem({
  report,
  timeZone,
}: {
  report: ReportView;
  timeZone: string;
}) {
  const announce = useAnnounce();
  const period = periodLabel(report);
  const download = useMutation({
    mutationFn: () => downloadReportFile(report.id, `${report.from}_${report.to}`),
    onSuccess: () => announce(t.downloaded),
    onError: (e) => announce(`${t.downloadFailed} ${describeError(e)}`, 'error'),
  });

  return (
    <li className={styles.item}>
      <article aria-labelledby={`report-${report.id}`}>
        <header className={styles.itemHead}>
          <h3 id={`report-${report.id}`}>{period}</h3>
          <span className={`${badge.badge} ${badge[TONE[report.status]]}`}>
            <span aria-hidden="true">{GLYPH[report.status]}</span>
            {t.status[report.status]}
          </span>
        </header>
        <p className={styles.muted}>{t.requestedAt(formatInstant(report.requestedAtUtc, timeZone))}</p>

        {report.status === 'failed' ? (
          <p className={styles.failure}>
            <span aria-hidden="true">⚠ </span>
            {failureText(report)}
          </p>
        ) : (
          <p>{t.statusHelp[report.status]}</p>
        )}

        {report.status === 'completed' ? (
          <Button
            onClick={() => download.mutate()}
            disabled={download.isPending}
            aria-label={t.downloadFor(period)}
          >
            {download.isPending ? t.downloading : t.download}
          </Button>
        ) : null}
      </article>
    </li>
  );
});
