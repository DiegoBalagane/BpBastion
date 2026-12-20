import { useId } from 'react';
import { Field } from '../../components/Field';
import { pl } from '../../i18n/pl';

/**
 * Searchable list = native input + <datalist>: typing filters the suggestions (substring match in every browser),
 * works with a screen reader and the mobile keyboard, and needs no extra library. The value is re-validated on save.
 */
export function TimeZoneField({
  value,
  zones,
  error,
  onChange,
}: {
  value: string;
  zones: readonly string[];
  error: string | undefined;
  onChange: (v: string) => void;
}) {
  const listId = useId();
  return (
    <>
      <Field
        label={pl.settings.timeZone}
        hint={pl.settings.timeZoneHint}
        value={value}
        list={listId}
        error={error}
        autoComplete="off"
        autoCapitalize="none"
        spellCheck={false}
        onChange={(e) => onChange(e.target.value)}
      />
      <datalist id={listId}>
        {zones.map((z) => (
          <option key={z} value={z} />
        ))}
      </datalist>
    </>
  );
}
