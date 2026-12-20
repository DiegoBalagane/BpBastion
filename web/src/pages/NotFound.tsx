import { Link } from 'react-router';
import { pl } from '../i18n/pl';

export function NotFound() {
  return (
    <section>
      <h1>{pl.pages.notFoundTitle}</h1>
      <p>{pl.pages.notFoundBody}</p>
      <p>
        <Link to="/">{pl.pages.backHome}</Link>
      </p>
    </section>
  );
}
