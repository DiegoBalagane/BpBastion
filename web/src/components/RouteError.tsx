import { isRouteErrorResponse, useRouteError } from 'react-router';
import { describeError } from '../api/problem';
import { pl } from '../i18n/pl';
import { ErrorPanel } from './ErrorPanel';

/** Router-level error element. It replaces the whole shell (it sits on the layout route), so it carries its own disclaimer. */
export function RouteError() {
  const error = useRouteError();
  if (isRouteErrorResponse(error) && error.status === 404) {
    return (
      <ErrorPanel
        message={pl.pages.notFoundBody}
        actionLabel={pl.pages.backHome}
        withDisclaimer
        onAction={() => window.location.assign('/')}
      />
    );
  }
  return (
    <ErrorPanel
      message={describeError(error)}
      actionLabel={pl.errors.reload}
      withDisclaimer
      onAction={() => window.location.reload()}
    />
  );
}
