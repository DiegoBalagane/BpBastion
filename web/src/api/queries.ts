import { keepPreviousData, queryOptions, useMutation, useQueryClient } from '@tanstack/react-query';
import { api } from './client';
import { toApiError } from './problem';
import type { components } from './schema';

export type Settings = components['schemas']['SettingsView'];
export type DayView = components['schemas']['DayView'];
export type SlotView = components['schemas']['SlotView'];
export type ReadingView = components['schemas']['ReadingView'];
export type Slot = components['schemas']['Slot'];
export type HistoryView = components['schemas']['HistoryView'];
export type StatsSummary = components['schemas']['StatsSummaryView'];
export type Variability = components['schemas']['VariabilityView'];
export type AlertView = components['schemas']['AlertView'];
export type SessionPoint = components['schemas']['SessionPoint'];

interface Result<T> {
  data?: T;
  error?: unknown;
  response: Response;
}

/** Turns an openapi-fetch result into a value or a thrown ApiError (so TanStack Query sees failures). */
async function unwrap<T>(call: Promise<Result<T>>): Promise<T> {
  const { data, error, response } = await call;
  if (!response.ok || data === undefined) throw toApiError(error, response);
  return data;
}

async function unwrapEmpty(call: Promise<{ error?: unknown; response: Response }>): Promise<void> {
  const { error, response } = await call;
  if (!response.ok) throw toApiError(error, response);
}

/** Query keys share a prefix per resource so one `invalidateQueries` after a write covers every range. */
export const keys = {
  settings: ['settings'] as const,
  day: (date: string) => ['day', date] as const,
  history: (from: string, to: string) => ['history', from, to] as const,
  summary: (from: string, to: string) => ['stats', 'summary', from, to] as const,
  variability: (from: string, to: string) => ['stats', 'variability', from, to] as const,
  alerts: ['alerts'] as const,
};

export const settingsQuery = () =>
  queryOptions({
    queryKey: keys.settings,
    queryFn: ({ signal }) => unwrap(api.GET('/api/settings', { signal })),
    staleTime: 5 * 60_000,
  });

export const dayQuery = (date: string) =>
  queryOptions({
    queryKey: keys.day(date),
    queryFn: ({ signal }) => unwrap(api.GET('/api/days/{date}', { params: { path: { date } }, signal })),
    // "Overdue" is time-dependent on the server: re-check now and then without user action.
    staleTime: 15_000,
    refetchInterval: 5 * 60_000,
  });

export const historyQuery = (from: string, to: string) =>
  queryOptions({
    queryKey: keys.history(from, to),
    queryFn: ({ signal }) => unwrap(api.GET('/api/history', { params: { query: { from, to } }, signal })),
    staleTime: 60_000,
    placeholderData: keepPreviousData,
  });

export const summaryQuery = (from: string, to: string) =>
  queryOptions({
    queryKey: keys.summary(from, to),
    queryFn: ({ signal }) =>
      unwrap(api.GET('/api/stats/summary', { params: { query: { from, to } }, signal })),
    staleTime: 60_000,
    placeholderData: keepPreviousData,
  });

export const variabilityQuery = (from: string, to: string) =>
  queryOptions({
    queryKey: keys.variability(from, to),
    queryFn: ({ signal }) =>
      unwrap(api.GET('/api/stats/variability', { params: { query: { from, to } }, signal })),
    staleTime: 60_000,
    placeholderData: keepPreviousData,
  });

export const alertsQuery = () =>
  queryOptions({
    queryKey: keys.alerts,
    queryFn: ({ signal }) => unwrap(api.GET('/api/alerts', { params: { query: {} }, signal })),
    staleTime: 60_000,
  });

export interface ReadingInput {
  systolic: number;
  diastolic: number;
  pulse: number | null;
  note: string | null;
}

/** Writes are pessimistic: the server enforces BR-1…BR-4 and a rate limit, so the UI waits for its answer. */
function useInvalidateAfterWrite() {
  const qc = useQueryClient();
  return () =>
    Promise.all([
      qc.invalidateQueries({ queryKey: ['day'] }),
      qc.invalidateQueries({ queryKey: ['history'] }),
      qc.invalidateQueries({ queryKey: ['stats'] }),
      qc.invalidateQueries({ queryKey: keys.alerts }),
    ]);
}

export function useRecordReading() {
  const invalidate = useInvalidateAfterWrite();
  return useMutation({
    mutationFn: (v: ReadingInput & { date: string; slot: Slot }) =>
      unwrap(api.POST('/api/readings', { body: v })),
    onSuccess: invalidate,
  });
}

export function useCorrectReading() {
  const invalidate = useInvalidateAfterWrite();
  return useMutation({
    mutationFn: ({ id, ...body }: ReadingInput & { id: string }) =>
      unwrapEmpty(api.PUT('/api/readings/{id}', { params: { path: { id } }, body })),
    onSuccess: invalidate,
  });
}

export function useRemoveReading() {
  const invalidate = useInvalidateAfterWrite();
  return useMutation({
    mutationFn: (id: string) => unwrapEmpty(api.DELETE('/api/readings/{id}', { params: { path: { id } } })),
    onSuccess: invalidate,
  });
}

// ---------------------------------------------------------------------------------------------------------------
// Alerts, detector comparison, reports, settings and account (S10d)
// ---------------------------------------------------------------------------------------------------------------

export type AlertStatus = components['schemas']['AlertStatus'];
export type AlertSeverity = components['schemas']['AnomalySeverity'];
export type DetectorComparison = components['schemas']['DetectorComparisonView'];
export type ReportView = components['schemas']['ReportResponse'];
export type ReportStatus = components['schemas']['ReportStatus'];
export type UpdateSettings = components['schemas']['UpdateSettingsRequest'];

export type AlertFilter = 'open' | 'acknowledged' | 'all';

const reportKeys = { list: ['reports'] as const };
export const comparisonKey = (from: string, to: string) => ['comparison', from, to] as const;

export const alertListQuery = (filter: AlertFilter) =>
  queryOptions({
    queryKey: [...keys.alerts, 'list', filter] as const,
    queryFn: ({ signal }) =>
      unwrap(
        api.GET('/api/alerts', {
          params: { query: filter === 'all' ? {} : { status: filter } },
          signal,
        }),
      ),
    staleTime: 30_000,
  });

export const comparisonQuery = (from: string, to: string) =>
  queryOptions({
    queryKey: comparisonKey(from, to),
    queryFn: ({ signal }) =>
      unwrap(api.GET('/api/analysis/detector-comparison', { params: { query: { from, to } }, signal })),
    staleTime: 30_000,
    placeholderData: keepPreviousData,
  });

export function useAcknowledgeAlert() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) =>
      unwrap(api.POST('/api/alerts/{id}/acknowledge', { params: { path: { id } } })),
    onSuccess: () =>
      Promise.all([
        qc.invalidateQueries({ queryKey: keys.alerts }),
        qc.invalidateQueries({ queryKey: ['comparison'] }),
      ]),
  });
}

/** POST /api/analysis/run answers 202: the work happens in the Worker, so refetch now and twice more shortly after. */
export function useRunAnalysis() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: () => unwrap(api.POST('/api/analysis/run', { body: { days: null } })),
    onSuccess: () => {
      const refetch = () =>
        Promise.all([
          qc.invalidateQueries({ queryKey: keys.alerts }),
          qc.invalidateQueries({ queryKey: ['comparison'] }),
        ]);
      void refetch();
      window.setTimeout(() => void refetch(), 4_000);
      window.setTimeout(() => void refetch(), 12_000);
    },
  });
}

const TERMINAL: readonly ReportStatus[] = ['completed', 'failed'];
export const isTerminal = (s: ReportStatus) => TERMINAL.includes(s);

/**
 * Polling interval for the report list: none once every report is terminal; otherwise it backs off with the age
 * of the oldest active report (2 s -> 5 s -> 10 s -> 15 s). The saga times out after 10 minutes, so a report
 * cannot stay active forever; the cap below stops polling a stuck one after 15 minutes.
 */
export function reportPollInterval(
  reports: readonly ReportView[] | undefined,
  now = Date.now(),
): number | false {
  if (!reports) return false;
  const active = reports.filter((r) => !isTerminal(r.status));
  if (active.length === 0) return false;
  const oldestAgeMs = Math.max(...active.map((r) => now - Date.parse(r.requestedAtUtc)));
  if (oldestAgeMs > 15 * 60_000) return false;
  if (oldestAgeMs < 30_000) return 2_000;
  if (oldestAgeMs < 120_000) return 5_000;
  if (oldestAgeMs < 300_000) return 10_000;
  return 15_000;
}

export const reportsQuery = () =>
  queryOptions({
    queryKey: reportKeys.list,
    queryFn: ({ signal }) => unwrap(api.GET('/api/reports', { signal })),
    staleTime: 0,
    refetchInterval: (query) => reportPollInterval(query.state.data),
    // Polling pauses while the tab is hidden (TanStack default) and resumes on focus.
  });

export function useRequestReport() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { from: string; to: string; reportId: string }) =>
      unwrap(api.POST('/api/reports', { body: v })),
    onSuccess: () => qc.invalidateQueries({ queryKey: reportKeys.list }),
  });
}

/** Downloads with the bearer header (never a token in the URL) and hands the PDF to the browser as a file. */
export async function downloadReportFile(id: string, period: string): Promise<void> {
  const { data, error, response } = await api.GET('/api/reports/{id}/download', {
    params: { path: { id } },
    parseAs: 'blob',
  });
  if (!response.ok || !data) throw toApiError(error, response);
  saveBlob(data, `raport-cisnienie-${period}.pdf`);
}

export async function downloadMyData(): Promise<void> {
  const { data, error, response } = await api.GET('/api/me/export', { parseAs: 'blob' });
  if (!response.ok || !data) throw toApiError(error, response);
  saveBlob(data, 'bp-bastion-moje-dane.json');
}

function saveBlob(blob: Blob, filename: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  document.body.append(a);
  a.click();
  a.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 10_000);
}

export function useUpdateSettings() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: UpdateSettings) => unwrap(api.PUT('/api/settings', { body })),
    onSuccess: async (saved) => {
      qc.setQueryData(keys.settings, saved);
      // Thresholds, slot times and zone change how stored data is classified and which day is "today".
      await Promise.all([
        qc.invalidateQueries({ queryKey: ['day'] }),
        qc.invalidateQueries({ queryKey: ['history'] }),
        qc.invalidateQueries({ queryKey: ['stats'] }),
      ]);
    },
  });
}

export function useDeleteAccount() {
  return useMutation({
    mutationFn: (password: string) => unwrapEmpty(api.DELETE('/api/me', { body: { password } })),
  });
}

export const authConfigQuery = () =>
  queryOptions({
    queryKey: ['auth-config'] as const,
    queryFn: ({ signal }) => unwrap(api.GET('/api/auth/config', { signal })),
    staleTime: 5 * 60_000,
    retry: false,
  });

export const mfaStatusQuery = () =>
  queryOptions({
    queryKey: ['mfa'] as const,
    queryFn: ({ signal }) => unwrap(api.GET('/api/me/mfa', { signal })),
  });

const consentKey = ['consent'] as const;

export const consentQuery = () =>
  queryOptions({
    queryKey: consentKey,
    queryFn: ({ signal }) => unwrap(api.GET('/api/me/consent', { signal })),
    staleTime: 60_000,
  });

export function useGrantConsent() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (version: string) => unwrapEmpty(api.POST('/api/me/consent', { body: { version } })),
    onSuccess: () => client.invalidateQueries({ queryKey: consentKey }),
  });
}

export function useWithdrawConsent() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: () => unwrapEmpty(api.DELETE('/api/me/consent')),
    onSuccess: async () => {
      // Drop cached health data first; the refetched consent then swaps the views for the consent screen.
      client.removeQueries({
        predicate: (q) => q.queryKey[0] !== consentKey[0] && q.queryKey[0] !== 'auth-config',
      });
      await client.invalidateQueries({ queryKey: consentKey });
    },
  });
}
