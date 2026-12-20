import { pl } from '../i18n/pl';

/** Error thrown by query/mutation functions when the Api answers with a non-2xx status. */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string | undefined;

  constructor(status: number, code: string | undefined, title?: string) {
    super(title ?? `HTTP ${status}`);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
  }
}

/** Builds an ApiError from an openapi-fetch error body (RFC 9457 ProblemDetails + `code` extension) and response. */
export function toApiError(body: unknown, response: Response): ApiError {
  let code: string | undefined;
  let title: string | undefined;
  if (typeof body === 'object' && body !== null) {
    const rec = body as Record<string, unknown>;
    if (typeof rec['code'] === 'string') code = rec['code'];
    if (typeof rec['title'] === 'string') title = rec['title'];
  }
  return new ApiError(response.status, code, title);
}

/** Maps any thrown value to a friendly Polish sentence. Server `detail` text is never shown to the user. */
export function describeError(error: unknown): string {
  if (error instanceof ApiError) {
    return (
      (error.code !== undefined ? pl.errors.byCode[error.code] : undefined) ??
      pl.errors.byStatus[error.status] ??
      (error.status >= 500 ? pl.errors.byStatus[500] : undefined) ??
      pl.errors.generic
    );
  }
  if (error instanceof TypeError) return pl.errors.network; // fetch rejects with TypeError on network failure
  return pl.errors.generic;
}
