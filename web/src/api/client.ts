import createClient, { type Middleware } from 'openapi-fetch';
import { getAccessToken } from '../auth/tokenStore';
import { refreshSession } from '../auth/session';
import type { paths } from './schema';

const AUTH_PREFIX = '/api/auth/';

/** fetch consumes a request body, so keep an unread copy to replay after a silent refresh (PUT/POST/DELETE with a body). */
const pristine = new WeakMap<Request, Request>();

/** Adds the bearer token; on a 401 from a non-auth call refreshes once (single flight) and retries. */
const auth: Middleware = {
  onRequest({ request }) {
    const token = getAccessToken();
    if (token && !new URL(request.url).pathname.startsWith(AUTH_PREFIX)) {
      request.headers.set('Authorization', `Bearer ${token}`);
    }
    if (request.body) pristine.set(request, request.clone());
    return request;
  },
  async onResponse({ request, response }) {
    const path = new URL(request.url).pathname;
    if (response.status !== 401 || path.startsWith(AUTH_PREFIX) || request.headers.has('X-BP-Retried')) {
      return undefined;
    }
    if (!(await refreshSession())) return undefined;
    const retry = new Request(pristine.get(request) ?? request, { headers: new Headers(request.headers) });
    retry.headers.set('Authorization', `Bearer ${getAccessToken() ?? ''}`);
    retry.headers.set('X-BP-Retried', '1');
    return fetch(retry);
  },
};

// Same-origin only (Vite proxy in dev, one host in production): the cookie and CORS stay trivial.
export const api = createClient<paths>({ baseUrl: '' });
api.use(auth);
