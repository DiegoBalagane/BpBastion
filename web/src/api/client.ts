import createClient, { type Middleware } from 'openapi-fetch';
import { getAccessToken } from '../auth/tokenStore';
import { refreshSession } from '../auth/session';
import type { paths } from './schema';

const AUTH_PREFIX = '/api/auth/';

/** Adds the bearer token; on a 401 from a non-auth call refreshes once (single flight) and retries. */
const auth: Middleware = {
  onRequest({ request }) {
    const token = getAccessToken();
    if (token && !new URL(request.url).pathname.startsWith(AUTH_PREFIX)) {
      request.headers.set('Authorization', `Bearer ${token}`);
    }
    return request;
  },
  async onResponse({ request, response }) {
    const path = new URL(request.url).pathname;
    if (response.status !== 401 || path.startsWith(AUTH_PREFIX) || request.headers.has('X-BP-Retried')) {
      return undefined;
    }
    if (!(await refreshSession())) return undefined;
    const retry = new Request(request, { headers: new Headers(request.headers) });
    retry.headers.set('Authorization', `Bearer ${getAccessToken() ?? ''}`);
    retry.headers.set('X-BP-Retried', '1');
    return fetch(retry);
  },
};

// Same-origin only (Vite proxy in dev, one host in production): the cookie and CORS stay trivial.
export const api = createClient<paths>({ baseUrl: '' });
api.use(auth);
