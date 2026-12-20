import { createBrowserRouter } from 'react-router';
import { PublicOnly, RequireAuth } from './auth/RequireAuth';
import { Layout } from './components/Layout';
import { RouteError } from './components/RouteError';
import { pl } from './i18n/pl';
import { AuthForm } from './pages/AuthForm';
import { NotFound } from './pages/NotFound';
import { Placeholder } from './pages/Placeholder';

const page = (p: { title: string; empty: string }) => <Placeholder title={p.title} body={p.empty} />;

export const router = createBrowserRouter([
  {
    element: <Layout />,
    errorElement: <RouteError />,
    children: [
      {
        element: <PublicOnly />,
        children: [
          {
            path: 'logowanie',
            element: <AuthForm mode="login" />,
            handle: { title: pl.auth.loginTitle },
          },
          {
            path: 'rejestracja',
            element: <AuthForm mode="register" />,
            handle: { title: pl.auth.registerTitle },
          },
        ],
      },
      {
        element: <RequireAuth />,
        children: [
          {
            index: true,
            lazy: async () => ({ Component: (await import('./features/today/TodayPage')).default }),
            handle: { title: pl.pages.today.title },
          },
          {
            path: 'historia',
            lazy: async () => ({ Component: (await import('./features/history/HistoryPage')).default }),
            handle: { title: pl.pages.history.title },
          },
          {
            path: 'alerty',
            element: page(pl.pages.alerts),
            handle: { title: pl.pages.alerts.title },
          },
          {
            path: 'raporty',
            element: page(pl.pages.reports),
            handle: { title: pl.pages.reports.title },
          },
          {
            path: 'ustawienia',
            element: page(pl.pages.settings),
            handle: { title: pl.pages.settings.title },
          },
        ],
      },
      { path: '*', element: <NotFound />, handle: { title: pl.pages.notFoundTitle } },
    ],
  },
]);
