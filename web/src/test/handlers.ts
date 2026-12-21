import { http, HttpResponse } from 'msw';
import * as fx from './fixtures';
import { server } from './server';

/** Default, healthy answers for every endpoint the main views call. */
export function mockHealthyApi() {
  server.use(
    http.get('/api/days/:date', () => HttpResponse.json(fx.emptyDay())),
    http.get('/api/history', () => HttpResponse.json(fx.history())),
    http.get('/api/stats/summary', () => HttpResponse.json(fx.summary())),
    http.get('/api/stats/variability', () => HttpResponse.json(fx.variability())),
    http.get('/api/alerts', () => HttpResponse.json([fx.alert()])),
    http.get('/api/analysis/detector-comparison', () =>
      HttpResponse.json({ from: fx.today(), to: fx.today(), detectors: [], totals: [], days: [] }),
    ),
    http.get('/api/reports', () => HttpResponse.json([fx.report({ status: 'completed' })])),
  );
}
