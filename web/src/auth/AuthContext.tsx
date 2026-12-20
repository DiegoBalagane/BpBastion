import { createContext, use, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { logout, onSessionChange, refreshSession } from './session';

type Status = 'restoring' | 'authenticated' | 'anonymous';

interface AuthValue {
  status: Status;
  signOut: () => Promise<void>;
}

const AuthContext = createContext<AuthValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<Status>('restoring');
  const queryClient = useQueryClient();

  useEffect(() => {
    const off = onSessionChange((authenticated) => {
      setStatus(authenticated ? 'authenticated' : 'anonymous');
      if (!authenticated) queryClient.clear(); // never keep another session's health data cached
    });
    // Silent restore: the HttpOnly cookie, if any, yields a fresh in-memory access token.
    void refreshSession().then((ok) => {
      if (!ok) setStatus((s) => (s === 'restoring' ? 'anonymous' : s));
    });
    return off;
  }, [queryClient]);

  const value = useMemo<AuthValue>(() => ({ status, signOut: logout }), [status]);
  return <AuthContext value={value}>{children}</AuthContext>;
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth(): AuthValue {
  const ctx = use(AuthContext);
  if (!ctx) throw new Error('useAuth must be used inside AuthProvider');
  return ctx;
}
