import { Navigate, Outlet, useLocation } from 'react-router';
import { Spinner } from '../components/Spinner';
import { useAuth } from './AuthContext';

export function RequireAuth() {
  const { status } = useAuth();
  const location = useLocation();
  if (status === 'restoring') return <Spinner />;
  if (status === 'anonymous') return <Navigate to="/logowanie" replace state={{ from: location.pathname }} />;
  return <Outlet />;
}

/** Login/register: signed-in users go straight to the app. */
export function PublicOnly() {
  const { status } = useAuth();
  if (status === 'restoring') return <Spinner />;
  if (status === 'authenticated') return <Navigate to="/" replace />;
  return <Outlet />;
}
