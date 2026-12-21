import { describe, expect, it } from 'vitest';
import { report } from '../test/fixtures';
import { isTerminal, reportPollInterval } from './queries';

const NOW = Date.parse('2026-12-20T12:00:00Z');
const ago = (ms: number) => new Date(NOW - ms).toISOString();

describe('reportPollInterval', () => {
  it('does not poll before data arrives', () => {
    expect(reportPollInterval(undefined, NOW)).toBe(false);
  });

  it('stops once every report is terminal', () => {
    const list = [report({ status: 'completed' }), report({ id: 'b', status: 'failed' })];
    expect(reportPollInterval(list, NOW)).toBe(false);
  });

  it('polls every 2 s for a fresh active report', () => {
    expect(reportPollInterval([report({ status: 'collecting', requestedAtUtc: ago(5_000) })], NOW)).toBe(
      2_000,
    );
  });

  it('backs off with age', () => {
    const at = (ms: number) =>
      reportPollInterval([report({ status: 'rendering', requestedAtUtc: ago(ms) })], NOW);
    expect(at(60_000)).toBe(5_000);
    expect(at(200_000)).toBe(10_000);
    expect(at(600_000)).toBe(15_000);
  });

  it('gives up on a report stuck for more than 15 minutes', () => {
    expect(
      reportPollInterval([report({ status: 'delivering', requestedAtUtc: ago(16 * 60_000) })], NOW),
    ).toBe(false);
  });

  it('keeps polling while any report is still active', () => {
    const list = [
      report({ status: 'completed' }),
      report({ id: 'b', status: 'requested', requestedAtUtc: ago(1_000) }),
    ];
    expect(reportPollInterval(list, NOW)).toBe(2_000);
  });
});

describe('isTerminal', () => {
  it('knows completed and failed only', () => {
    expect(['requested', 'collecting', 'rendering', 'delivering'].some((s) => isTerminal(s as never))).toBe(
      false,
    );
    expect(isTerminal('completed') && isTerminal('failed')).toBe(true);
  });
});
