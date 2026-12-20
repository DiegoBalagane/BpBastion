import { isRouteErrorResponse, useRouteError } from 'react-router';
import { describeError } from '../api/problem';
import { pl } from '../i18n/pl';
import { ErrorPanel } from './ErrorPanel';

/** Router-level error element: renders inside the shell, so nav, skip-link and disclaimer stay available. */
export function RouteError() {
  const error = useRouteError();
  if (isRouteErrorResponse(error) && error.status === 404) {
    return (
      <ErrorPanel
        message={pl.pages.notFoundBody}
        actionLabel={pl.pages.backHome}
        onAction={() => window.location.assign('/')}
      />
    );
  }
  return (
    <ErrorPanel
      message={describeError(error)}
      actionLabel={pl.errors.reload}
      onAction={() => window.location.reload()}
    />
  );
}
