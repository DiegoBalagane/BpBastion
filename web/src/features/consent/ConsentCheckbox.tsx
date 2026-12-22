import { useId } from 'react';
import { Link } from 'react-router';
import { consentPl, privacyPl } from '../../i18n/privacy';
import styles from './Consent.module.css';

interface Props {
  checked: boolean;
  onChange: (checked: boolean) => void;
  error?: string | undefined;
}

/** The separate, unticked box of GDPR art. 9(2)(a): never bundled with anything else. */
export function ConsentCheckbox({ checked, onChange, error }: Props) {
  const errorId = useId();

  return (
    <div className={styles.consent}>
      <p className={styles.policyLink}>
        {consentPl.readPolicy}{' '}
        <Link to="/polityka-prywatnosci" target="_blank">
          {privacyPl.link}
        </Link>
      </p>
      <label className={styles.check}>
        <input
          type="checkbox"
          name="healthConsent"
          checked={checked}
          onChange={(e) => onChange(e.target.checked)}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
        />
        <span>{consentPl.checkbox}</span>
      </label>
      {error ? (
        <p id={errorId} className={styles.error}>
          <span aria-hidden="true">⚠ </span>
          {error}
        </p>
      ) : null}
    </div>
  );
}
