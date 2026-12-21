import { describe, expect, it } from 'vitest';
import { pl } from '../i18n/pl';
import { ApiError, describeError, toApiError } from './problem';

describe('toApiError', () => {
  it('reads the stable `code` extension and title from a ProblemDetails body', () => {
    const e = toApiError(
      { title: 'Bad', code: 'reports.range_inverted' },
      new Response(null, { status: 400 }),
    );
    expect(e).toMatchObject({ status: 400, code: 'reports.range_inverted', message: 'Bad' });
  });

  it('survives a body that is not an object', () => {
    const e = toApiError('<html>502</html>', new Response(null, { status: 502 }));
    expect(e.status).toBe(502);
    expect(e.code).toBeUndefined();
  });
});

describe('describeError', () => {
  it('prefers the code mapping over the status mapping', () => {
    expect(describeError(new ApiError(400, 'reports.range_inverted'))).toBe(
      pl.errors.byCode['reports.range_inverted'],
    );
  });

  it('falls back to the status when the code is unknown', () => {
    expect(describeError(new ApiError(429, 'something.new'))).toBe(pl.errors.byStatus[429]);
  });

  it('maps any unlisted 5xx to the server-error text', () => {
    expect(describeError(new ApiError(502, undefined))).toBe(pl.errors.byStatus[500]);
  });

  it('maps an unlisted 4xx to the generic text', () => {
    expect(describeError(new ApiError(418, undefined))).toBe(pl.errors.generic);
  });

  it('maps a fetch TypeError to the network text', () => {
    expect(describeError(new TypeError('Failed to fetch'))).toBe(pl.errors.network);
  });

  it('never leaks server detail text', () => {
    const e = new ApiError(500, undefined, 'System.NullReferenceException at Foo.Bar');
    expect(describeError(e)).not.toContain('NullReference');
  });
});
