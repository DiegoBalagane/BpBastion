import { memo, useEffect, useRef, useState } from 'react';
import { Button } from '../../components/Button';
import { Notice } from '../../components/Notice';
import { StatusBadge } from '../../components/StatusBadge';
import { describeError } from '../../api/problem';
import { useRemoveReading, type ReadingView, type Settings, type SlotView } from '../../api/queries';
import { classify, isCritical } from '../../lib/classification';
import { formatDateLong, formatTime } from '../../lib/dates';
import { pl } from '../../i18n/pl';
import { ReadingForm } from './ReadingForm';
import styles from './Today.module.css';

const MAX_READINGS = 3;
const nf = new Intl.NumberFormat('pl-PL', { maximumFractionDigits: 1 });

const SLOT_GLYPH = { missing: '○', done: '✓', overdue: '◷' } as const;

type Mode =
  { kind: 'idle' } | { kind: 'add' } | { kind: 'edit'; id: string } | { kind: 'remove'; id: string };

interface Props {
  slot: SlotView;
  date: string;
  today: string;
  thresholds: Settings['thresholds'];
}

export const SlotCard = memo(function SlotCard({ slot, date, today, thresholds }: Props) {
  const [mode, setMode] = useState<Mode>({ kind: 'idle' });
  const [flash, setFlash] = useState<string | null>(null);
  const flashRef = useRef<HTMLParagraphElement>(null);
  const addRef = useRef<HTMLButtonElement>(null);
  const remove = useRemoveReading();
  const label = pl.slots[slot.slot];
  const count = slot.readings.length;
  const headingId = `slot-${slot.slot}`;

  useEffect(() => {
    if (flash) flashRef.current?.focus();
  }, [flash]);

  const idle = () => setMode({ kind: 'idle' });

  return (
    <article className={styles.card} aria-labelledby={headingId}>
      <header className={styles.cardHead}>
        <h2 id={headingId}>{label}</h2>
        <span className={`${styles.slotStatus} ${styles[`s_${slot.status}`]}`}>
          <span aria-hidden="true">{SLOT_GLYPH[slot.status]}</span>
          {pl.slots[slot.status]}
        </span>
      </header>
      <p className={styles.muted}>
        {pl.today.slotTime(formatTime(slot.slotTime), formatTime(slot.overdueAfter))}
      </p>

      {flash ? (
        <p ref={flashRef} tabIndex={-1} role="status" className={styles.flash}>
          <span aria-hidden="true">✓ </span>
          {flash}
        </p>
      ) : null}

      {count === 0 ? (
        <p className={styles.muted}>{pl.today.noReadings}</p>
      ) : (
        <>
          <p className={styles.muted}>{pl.today.readingsCount(count)}</p>
          <ol className={styles.readings}>
            {slot.readings.map((r, i) => (
              <ReadingRow
                key={String(r.id)}
                reading={r}
                index={i}
                thresholds={thresholds}
                mode={mode}
                date={date}
                today={today}
                slot={slot.slot}
                removing={remove.isPending}
                removeError={remove.error}
                onMode={setMode}
                onSaved={(m) => {
                  setFlash(m === 'edit' ? pl.today.updated : pl.today.saved);
                  idle();
                }}
                onConfirmRemove={(id) =>
                  remove.mutate(id, {
                    onSuccess: () => {
                      setFlash(pl.today.removed);
                      idle();
                    },
                  })
                }
              />
            ))}
          </ol>
          {slot.average ? (
            <div className={styles.average}>
              <p className={styles.avgLabel}>{pl.today.average}</p>
              <p className={styles.avgValue}>
                <span className={styles.num}>
                  {nf.format(slot.average.systolic)}/{nf.format(slot.average.diastolic)}
                </span>{' '}
                <span className={styles.muted}>{pl.today.unit}</span>
                {slot.average.pulse != null ? (
                  <span className={styles.muted}>
                    {' '}
                    · {pl.today.pulseShort} {nf.format(slot.average.pulse)}
                  </span>
                ) : null}
              </p>
              <StatusBadge
                kind={
                  isCritical(slot.average.systolic, slot.average.diastolic, thresholds)
                    ? 'critical'
                    : classify(slot.average.systolic, slot.average.diastolic, thresholds)
                }
              />
            </div>
          ) : null}
        </>
      )}

      {mode.kind === 'add' ? (
        <ReadingForm
          slot={slot.slot}
          date={date}
          today={today}
          onCancel={() => {
            idle();
            requestAnimationFrame(() => addRef.current?.focus());
          }}
          onSaved={(saved) => {
            setFlash(saved.date === date ? pl.today.saved : pl.today.savedFor(formatDateLong(saved.date)));
            idle();
          }}
        />
      ) : count < MAX_READINGS ? (
        <Button ref={addRef} className={styles.addBtn} onClick={() => setMode({ kind: 'add' })} block>
          {count === 0 ? pl.today.add : pl.today.addAnother}
        </Button>
      ) : (
        <p className={styles.muted}>{pl.today.full}</p>
      )}
    </article>
  );
});

interface RowProps {
  reading: ReadingView;
  index: number;
  thresholds: Settings['thresholds'];
  mode: Mode;
  date: string;
  today: string;
  slot: SlotView['slot'];
  removing: boolean;
  removeError: unknown;
  onMode: (m: Mode) => void;
  onSaved: (m: 'add' | 'edit') => void;
  onConfirmRemove: (id: string) => void;
}

function ReadingRow({
  reading,
  index,
  thresholds,
  mode,
  date,
  today,
  slot,
  removing,
  removeError,
  onMode,
  onSaved,
  onConfirmRemove,
}: RowProps) {
  const id = String(reading.id);
  const value = `${reading.systolic}/${reading.diastolic}`;
  const cancelRef = useRef<HTMLButtonElement>(null);
  const confirming = mode.kind === 'remove' && mode.id === id;

  useEffect(() => {
    if (confirming) cancelRef.current?.focus();
  }, [confirming]);

  if (mode.kind === 'edit' && mode.id === id) {
    return (
      <li className={styles.row}>
        <ReadingForm
          slot={slot}
          date={date}
          today={today}
          editing={{
            id,
            systolic: reading.systolic,
            diastolic: reading.diastolic,
            pulse: reading.pulse,
            note: reading.note,
          }}
          onCancel={() => onMode({ kind: 'idle' })}
          onSaved={(_, m) => onSaved(m)}
        />
      </li>
    );
  }

  return (
    <li className={styles.row}>
      <p className={styles.rowMain} aria-label={pl.today.ariaReading(index + 1, `${value} ${pl.today.unit}`)}>
        <span className={styles.rowValue}>{value}</span> <span className={styles.muted}>{pl.today.unit}</span>
        {reading.pulse != null ? (
          <span className={styles.muted}>
            {' '}
            · {pl.today.pulseShort} {reading.pulse}
          </span>
        ) : null}
        {reading.isBackfilled ? <span className={styles.tag}>{pl.today.backfilled}</span> : null}
        {isCritical(reading.systolic, reading.diastolic, thresholds) ? (
          <>
            {' '}
            <StatusBadge kind="critical" />
          </>
        ) : null}
      </p>
      {reading.note ? <Note text={reading.note} /> : null}
      {confirming ? (
        <div role="group" aria-label={pl.today.confirmRemove(value)} className={styles.confirm}>
          <p>{pl.today.confirmRemove(value)}</p>
          {removeError ? <Notice tone="error">{describeError(removeError)}</Notice> : null}
          <div className={styles.actions}>
            <Button disabled={removing} onClick={() => onConfirmRemove(id)}>
              {pl.today.confirmRemoveYes}
            </Button>
            <Button ref={cancelRef} variant="secondary" onClick={() => onMode({ kind: 'idle' })}>
              {pl.today.cancel}
            </Button>
          </div>
        </div>
      ) : (
        <div className={styles.actions}>
          <Button variant="secondary" onClick={() => onMode({ kind: 'edit', id })}>
            {pl.today.edit}
            <span className={styles.sr}> {pl.today.ariaReading(index + 1, value)}</span>
          </Button>
          <Button variant="secondary" onClick={() => onMode({ kind: 'remove', id })}>
            {pl.today.remove}
            <span className={styles.sr}> {pl.today.ariaReading(index + 1, value)}</span>
          </Button>
        </div>
      )}
    </li>
  );
}

const NOTE_PREVIEW = 140;

/** Notes may be up to 500 characters: show a preview with an explicit expand control. */
function Note({ text }: { text: string }) {
  const [open, setOpen] = useState(false);
  const long = text.length > NOTE_PREVIEW;
  return (
    <div className={styles.noteBox}>
      <p className={`${styles.note} ${long && !open ? styles.clamped : ''}`}>{text}</p>
      {long ? (
        <button
          type="button"
          className={styles.linkBtn}
          aria-expanded={open}
          onClick={() => setOpen((o) => !o)}
        >
          {open ? pl.today.noteLess : pl.today.noteMore}
        </button>
      ) : null}
    </div>
  );
}
