import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api, refreshSession, setSessionExpiredHandler, type User } from '../api/client';

type AuthState =
  | { status: 'loading' }
  | { status: 'anonymous' }
  | { status: 'authenticated'; user: User };

interface AuthContextValue {
  state: AuthState;
  login: (email: string, password: string) => Promise<void>;
  register: (email: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({ status: 'loading' });
  const queryClient = useQueryClient();

  const signedOut = useCallback(() => {
    queryClient.clear(); // never show the previous user's data to the next one
    setState({ status: 'anonymous' });
  }, [queryClient]);

  // On page load: the access token is gone (it only lived in memory), but the HttpOnly
  // refresh cookie survives. Exchange it for a new access token to restore the session.
  useEffect(() => {
    let cancelled = false;
    setSessionExpiredHandler(signedOut);

    (async () => {
      if (await refreshSession()) {
        try {
          const user = await api.me();
          if (!cancelled) setState({ status: 'authenticated', user });
          return;
        } catch {
          // fall through to signed out
        }
      }
      if (!cancelled) setState({ status: 'anonymous' });
    })();

    return () => {
      cancelled = true;
    };
  }, [signedOut]);

  const login = useCallback(async (email: string, password: string) => {
    await api.login(email, password);
    setState({ status: 'authenticated', user: await api.me() });
  }, []);

  const register = useCallback(
    async (email: string, password: string) => {
      await api.register(email, password);
      await login(email, password);
    },
    [login],
  );

  const logout = useCallback(async () => {
    try {
      await api.logout();
    } finally {
      signedOut();
    }
  }, [signedOut]);

  const value = useMemo(() => ({ state, login, register, logout }), [state, login, register, logout]);
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);
  if (!context) throw new Error('useAuth must be used inside <AuthProvider>');
  return context;
}
