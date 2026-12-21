/** Only same-app absolute paths are honoured: no `//host` or `https:` open redirects. */
export function safeReturnPath(from: unknown): string {
  return typeof from === 'string' && from.startsWith('/') && !from.startsWith('//') ? from : '/';
}
