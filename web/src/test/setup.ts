import '@testing-library/jest-dom/vitest';
import { cleanup, configure } from '@testing-library/react';
import { afterAll, afterEach, expect } from 'vitest';
import { toHaveNoViolations } from 'jest-axe';
import { endSession } from '../auth/session';
import { server } from './server';

expect.extend(toHaveNoViolations);

// Pages are lazy chunks: the first findBy* also waits for Vite to transform them, which takes over the default 1 s on a
// busy machine. This only bounds how long a missing element is awaited; a passing test does not get slower.
configure({ asyncUtilTimeout: 5_000 });

// The interceptor must patch fetch BEFORE any module captures it (openapi-fetch reads globalThis.fetch once).
server.listen();

// A request without a handler is a test bug (it would hit the real network): record it and fail the test.
const unhandled: string[] = [];
server.events.on('request:unhandled', ({ request }) => {
  unhandled.push(`${request.method} ${request.url}`);
});

// Node's fetch/Request reject relative URLs, but the app talks to same-origin paths (`/api/...`).
const base = window.location.origin;
const absolutize = (input: RequestInfo | URL): RequestInfo | URL =>
  typeof input === 'string' && input.startsWith('/') ? new URL(input, base).href : input;
const NativeRequest = globalThis.Request;
globalThis.Request = class extends NativeRequest {
  constructor(input: RequestInfo | URL, init?: RequestInit) {
    super(absolutize(input), init);
  }
};

// jsdom has no ResizeObserver / scrollTo; Recharts and focus helpers expect them.
globalThis.ResizeObserver ??= class {
  observe() {}
  unobserve() {}
  disconnect() {}
};
window.scrollTo = () => undefined;

// jsdom has no modal dialogs: the open flag is all the components rely on.
if (!('showModal' in HTMLDialogElement.prototype)) {
  Object.assign(HTMLDialogElement.prototype, {
    showModal(this: HTMLDialogElement) {
      this.open = true;
    },
    close(this: HTMLDialogElement) {
      this.open = false;
    },
  });
}

afterEach(() => {
  cleanup();
  const missed = unhandled.splice(0);
  if (missed.length > 0) throw new Error(`Unhandled requests (add an MSW handler):\n${missed.join('\n')}`);
  server.resetHandlers();
  endSession(); // the access token and refresh timer are module state: never leak them between tests
});
afterAll(() => server.close());
