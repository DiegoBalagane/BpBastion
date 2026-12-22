import { useMemo, useRef, useState, type FormEvent } from 'react';
import { describeError } from '../../api/problem';
import { useUpdateSettings, type Settings } from '../../api/queries';
import { useAnnounce } from '../../components/Announcer';
import { Button } from '../../components/Button';
import { Field } from '../../components/Field';
import { Notice } from '../../components/Notice';
import { pl } from '../../i18n/pl';
import { formatTime } from '../../lib/dates';
import { BOUNDS, validateSettings, type Errors, type FieldName, type FormValues } from './validation';
import { TimeZoneField } from './TimeZoneField';
import { listTimeZones } from './zones';
import styles from './Settings.module.css';

const t = pl.settings;
const DEFAULTS = {
  normalSys: '130',
  normalDia: '80',
  elevatedSys: '135',
  elevatedDia: '85',
  criticalSys: '180',
  criticalDia: '110',
} as const;

function toForm(s: Settings): FormValues {
  return {
    timeZoneId: s.timeZoneId,
    morning: formatTime(s.morningSlotTime),
    evening: formatTime(s.eveningSlotTime),
    grace: String(s.graceMinutes),
    normalSys: String(s.thresholds.normalSystolicBelow),
    normalDia: String(s.thresholds.normalDiastolicBelow),
    elevatedSys: String(s.thresholds.elevatedSystolicFrom),
    elevatedDia: String(s.thresholds.elevatedDiastolicFrom),
    criticalSys: String(s.thresholds.criticalSystolicFrom),
    criticalDia: String(s.thresholds.criticalDiastolicFrom),
    reminderOptOut: s.reminderOptOut,
    displayName: s.displayName,
    email: s.email,
    currentPassword: '',
  };
}

const ORDER: FieldName[] = [
  'timeZoneId',
  'morning',
  'evening',
  'grace',
  'normalSys',
  'normalDia',
  'elevatedSys',
  'elevatedDia',
  'criticalSys',
  'criticalDia',
  'displayName',
  'email',
  'currentPassword',
];

export function SettingsForm({ settings }: { settings: Settings }) {
  const [saved, setSaved] = useState(settings);
  const [values, setValues] = useState<FormValues>(() => toForm(settings));
  const [errors, setErrors] = useState<Errors>({});
  const [serverError, setServerError] = useState<string | null>(null);
  const update = useUpdateSettings();
  const announce = useAnnounce();
  const summaryRef = useRef<HTMLDivElement>(null);
  const zones = useMemo(() => listTimeZones(saved.timeZoneId), [saved.timeZoneId]);
  const zoneSet = useMemo(() => new Set(zones), [zones]);

  const baseline = useMemo(() => toForm(saved), [saved]);
  const dirty = (Object.keys(baseline) as FieldName[]).some((k) => baseline[k] !== values[k]);
  const emailChanged = values.email.trim().toLowerCase() !== saved.email.toLowerCase();

  const set = <K extends FieldName>(key: K, value: FormValues[K]) => {
    setValues((v) => ({ ...v, [key]: value }));
    setErrors((e) => (e[key] ? { ...e, [key]: undefined } : e));
  };
  const text = (key: FieldName) => (e: { target: { value: string } }) => set(key, e.target.value as never);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setServerError(null);
    const found = validateSettings(values, {
      zones: zoneSet,
      originalZone: saved.timeZoneId,
      originalEmail: saved.email,
    });
    setErrors(found);
    if (Object.values(found).some(Boolean)) {
      queueMicrotask(() => summaryRef.current?.focus());
      return;
    }
    const n = (k: keyof typeof BOUNDS) => Number(values[k].trim());
    update.mutate(
      {
        timeZoneId: values.timeZoneId,
        morningSlotTime: `${values.morning}:00`,
        eveningSlotTime: `${values.evening}:00`,
        graceMinutes: Number(values.grace.trim()),
        thresholds: {
          normalSystolicBelow: n('normalSys'),
          normalDiastolicBelow: n('normalDia'),
          elevatedSystolicFrom: n('elevatedSys'),
          elevatedDiastolicFrom: n('elevatedDia'),
          criticalSystolicFrom: n('criticalSys'),
          criticalDiastolicFrom: n('criticalDia'),
        },
        reminderOptOut: values.reminderOptOut,
        displayName: values.displayName.trim(),
        email: values.email.trim(),
        currentPassword: emailChanged ? values.currentPassword : null,
      },
      {
        onSuccess: (view) => {
          setSaved(view);
          setValues(toForm(view));
          announce(t.saved);
        },
        onError: (err) => {
          const message = `${t.saveFailed} ${describeError(err)}`;
          setServerError(message);
          announce(message, 'error');
        },
      },
    );
  };

  const errorList = ORDER.map((k) => errors[k]).filter((m): m is string => Boolean(m));
  const num = (key: keyof typeof BOUNDS, label: string) => (
    <Field
      label={label}
      type="number"
      inputMode="numeric"
      min={BOUNDS[key][0]}
      max={BOUNDS[key][1]}
      value={values[key]}
      onChange={text(key)}
      error={errors[key]}
      autoComplete="off"
    />
  );

  return (
    <form noValidate onSubmit={submit} className={styles.form}>
      {errorList.length > 0 ? (
        <div ref={summaryRef} tabIndex={-1} role="alert" className={styles.summary}>
          <Notice tone="error">
            <p>{t.summary}</p>
            <ul>
              {errorList.map((m, i) => (
                <li key={i}>{m}</li>
              ))}
            </ul>
          </Notice>
        </div>
      ) : null}

      <section aria-labelledby="set-schedule" className={styles.card}>
        <h2 id="set-schedule">{t.sections.schedule}</h2>
        <TimeZoneField
          value={values.timeZoneId}
          zones={zones}
          error={errors.timeZoneId}
          onChange={(v) => set('timeZoneId', v)}
        />
        <div className={styles.pair}>
          <Field
            label={t.morning}
            type="time"
            value={values.morning}
            onChange={text('morning')}
            error={errors.morning}
          />
          <Field
            label={t.evening}
            type="time"
            value={values.evening}
            onChange={text('evening')}
            error={errors.evening}
          />
        </div>
        <Field
          label={t.grace}
          hint={t.graceHint}
          type="number"
          inputMode="numeric"
          min={0}
          max={480}
          value={values.grace}
          onChange={text('grace')}
          error={errors.grace}
        />
      </section>

      <section aria-labelledby="set-thresholds" className={styles.card}>
        <h2 id="set-thresholds">{t.sections.thresholds}</h2>
        <div className={styles.warning} role="note">
          <p className={styles.warningTitle}>
            <span aria-hidden="true">⚠ </span>
            {t.thresholdsWarningTitle}
          </p>
          <p>{t.thresholdsWarning}</p>
        </div>
        {(
          [
            ['normal', 'normalSys', 'normalDia'],
            ['elevated', 'elevatedSys', 'elevatedDia'],
            ['critical', 'criticalSys', 'criticalDia'],
          ] as const
        ).map(([group, sys, dia]) => (
          <fieldset key={group} className={styles.group}>
            <legend>{t.thresholdGroup[group]}</legend>
            <p className={styles.hint}>
              {t.thresholdsHint(BOUNDS[sys][0], BOUNDS[sys][1], BOUNDS[dia][0], BOUNDS[dia][1])}
            </p>
            <div className={styles.pair}>
              {num(sys, t.systolicShort)}
              {num(dia, t.diastolicShort)}
            </div>
          </fieldset>
        ))}
        <Button variant="secondary" onClick={() => setValues((v) => ({ ...v, ...DEFAULTS }))}>
          {t.thresholdsReset}
        </Button>
      </section>

      <section aria-labelledby="set-reminders" className={styles.card}>
        <h2 id="set-reminders">{t.sections.reminders}</h2>
        <label className={styles.check}>
          <input
            type="checkbox"
            checked={values.reminderOptOut}
            onChange={(e) => set('reminderOptOut', e.target.checked)}
          />
          <span>{t.reminderOptOut}</span>
        </label>
        <p className={styles.hint}>{t.reminderHint}</p>
      </section>

      <section aria-labelledby="set-account" className={styles.card}>
        <h2 id="set-account">{t.sections.account}</h2>
        <Field
          label={t.displayName}
          value={values.displayName}
          onChange={text('displayName')}
          error={errors.displayName}
          autoComplete="name"
          maxLength={80}
        />
        <Field
          label={t.email}
          type="email"
          value={values.email}
          onChange={text('email')}
          error={errors.email}
          autoComplete="email"
        />
        {saved.pendingEmail ? <Notice tone="info">{t.emailPending(saved.pendingEmail)}</Notice> : null}
        {emailChanged ? (
          <Field
            label={t.currentPassword}
            hint={t.emailChangeHint}
            type="password"
            value={values.currentPassword}
            onChange={text('currentPassword')}
            error={errors.currentPassword}
            autoComplete="current-password"
          />
        ) : null}
      </section>

      {serverError ? <Notice tone="error">{serverError}</Notice> : null}
      <div className={styles.saveBar}>
        <Button type="submit" disabled={update.isPending || !dirty}>
          {update.isPending ? t.saving : t.save}
        </Button>
        {dirty ? (
          <>
            <Button
              variant="secondary"
              onClick={() => {
                setValues(toForm(saved));
                setErrors({});
                setServerError(null);
              }}
            >
              {t.reset}
            </Button>
            <span className={styles.hint} role="status">
              {t.unsaved}
            </span>
          </>
        ) : null}
      </div>
    </form>
  );
}
