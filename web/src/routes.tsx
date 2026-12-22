import { createBrowserRouter, type RouteObject } from 'react-router';
import { PublicOnly, RequireAuth } from './auth/RequireAuth';
import { Layout } from './components/Layout';
import { RouteError } from './components/RouteError';
import { ConsentGate } from './features/consent/ConsentGate';
import { privacyPl } from './i18n/privacy';
import { pl } from './i18n/pl';
import {
  ConfirmEmailPage,
  ForgotPasswordPage,
  ResendConfirmationPage,
  ResetPasswordPage,
} from './pages/AccountPages';
import { AuthForm } from './pages/AuthForm';
import { NotFound } from './pages/NotFound';

export const routes: RouteObject[] = [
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
      // Reached from e-mails: usable signed in or not.
      { path: 'potwierdz-email', element: <ConfirmEmailPage />, handle: { title: pl.account.confirmTitle } },
      { path: 'nowe-haslo', element: <ResetPasswordPage />, handle: { title: pl.account.resetTitle } },
      {
        path: 'zapomniane-haslo',
        element: <ForgotPasswordPage />,
        handle: { title: pl.account.forgotTitle },
      },
      {
        path: 'wyslij-potwierdzenie',
        element: <ResendConfirmationPage />,
        handle: { title: pl.account.resendTitle },
      },
      {
        path: 'polityka-prywatnosci',
        lazy: async () => ({ Component: (await import('./features/privacy/PrivacyPage')).default }),
        handle: { title: privacyPl.title },
      },
      {
        element: <RequireAuth />,
        children: [
          {
            element: <ConsentGate />,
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
                lazy: async () => ({ Component: (await import('./features/alerts/AlertsPage')).default }),
                handle: { title: pl.pages.alerts.title },
              },
              {
                path: 'raporty',
                lazy: async () => ({ Component: (await import('./features/reports/ReportsPage')).default }),
                handle: { title: pl.pages.reports.title },
              },
              {
                path: 'ustawienia',
                lazy: async () => ({ Component: (await import('./features/settings/SettingsPage')).default }),
                handle: { title: pl.pages.settings.title },
              },
            ],
          },
        ],
      },
      { path: '*', element: <NotFound />, handle: { title: pl.pages.notFoundTitle } },
    ],
  },
];

export const router = createBrowserRouter(routes);
