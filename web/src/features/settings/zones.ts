/** IANA ids the browser knows. `supportedValuesOf` is missing in very old engines; the field then accepts typed ids. */
export function listTimeZones(current: string): string[] {
  let zones: string[] = [];
  try {
    zones = Intl.supportedValuesOf('timeZone');
  } catch {
    zones = [];
  }
  return zones.includes(current) ? zones : [current, ...zones];
}
