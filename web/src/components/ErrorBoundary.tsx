import { Component, type ReactNode } from 'react';
import { describeError } from '../api/problem';
import { pl } from '../i18n/pl';
import { ErrorPanel } from './ErrorPanel';

interface State {
  error: unknown;
}

/** Outermost safety net for render errors outside the router. Logs only the error class (messages may carry data). */
export class ErrorBoundary extends Component<{ children: ReactNode }, State> {
  override state: State = { error: null };

  static getDerivedStateFromError(error: unknown): State {
    return { error };
  }

  override componentDidCatch(error: unknown): void {
    console.error('Unhandled render error:', error instanceof Error ? error.name : typeof error);
  }

  override render() {
    if (this.state.error === null) return this.props.children;
    return (
      <ErrorPanel
        message={describeError(this.state.error)}
        actionLabel={pl.errors.reload}
        onAction={() => window.location.reload()}
        withDisclaimer
      />
    );
  }
}
