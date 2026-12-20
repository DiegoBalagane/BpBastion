import type { StatusKind } from './classification';

/** Shape per status (DESIGN.md): also used as chart/alert marker shapes. */
export const STATUS_GLYPH: Record<StatusKind, string> = {
  normal: '●',
  borderline: '▲',
  elevated: '◆',
  critical: '■',
};
