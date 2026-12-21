import { Navigate, Outlet, useLocation } from 'react-router';
import { Spinner } from '../components/Spinner';
import { useAuth } from './AuthContext';
import { safeReturnPath } from './returnPath';

export function RequireAuth() {
  const { status } = useAuth();
  const location = useLocation();
  if (status === 'restoring') return <Spinner />;
  if (status === 'anonymous') return <Navigate to="/logowanie" replace state={{ from: location.pathname }} />;
  return <Outlet />;
}

/** Login/register: signed-in users go straight to the app (or back to the page they asked for). */
export function PublicOnly() {
  const { status } = useAuth();
  const location = useLocation();
  if (status === 'restoring') return <Spinner />;
  if (status === 'authenticated') {
    const from = (location.state as { from?: string } | null)?.from;
    return <Navigate to={safeReturnPath(from)} replace />;
  }
  return <Outlet />;
}
