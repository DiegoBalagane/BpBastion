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
