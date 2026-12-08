import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { api, getToken, setToken, setUnauthorizedHandler } from "../api/client";
import type { LoginResponse, UserInfo } from "../api/types";

interface AuthState {
  user: UserInfo | null;
  loading: boolean;
  login: (email: string, password: string) => Promise<UserInfo>;
  changePassword: (current: string, next: string) => Promise<UserInfo>;
  changeEmail: (newEmail: string, currentPassword: string) => Promise<UserInfo>;
  refreshUser: () => Promise<void>;
  logout: () => void;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<UserInfo | null>(null);
  const [loading, setLoading] = useState(true);
  const queryClient = useQueryClient();

  const logout = useCallback(() => {
    setToken(null);
    setUser(null);
    queryClient.clear();
  }, [queryClient]);

  useEffect(() => {
    setUnauthorizedHandler(logout);
    if (!getToken()) {
      setLoading(false);
      return;
    }
    api
      .get<UserInfo>("/auth/me")
      .then(setUser)
      .catch(() => setToken(null))
      .finally(() => setLoading(false));
  }, [logout]);

  const login = async (email: string, password: string) => {
    const res = await api.post<LoginResponse>("/auth/login", { email, password });
    setToken(res.token);
    setUser(res.user);
    return res.user;
  };

  const changePassword = async (currentPassword: string, newPassword: string) => {
    const res = await api.post<LoginResponse>("/auth/change-password", { currentPassword, newPassword });
    setToken(res.token);
    setUser(res.user);
    return res.user;
  };

  const changeEmail = async (newEmail: string, currentPassword: string) => {
    const res = await api.put<LoginResponse>("/auth/email", { newEmail, currentPassword });
    setToken(res.token);
    setUser(res.user);
    return res.user;
  };

  const refreshUser = async () => {
    try {
      setUser(await api.get<UserInfo>("/auth/me"));
    } catch {
      /* yoksay */
    }
  };

  return (
    <AuthContext.Provider value={{ user, loading, login, changePassword, changeEmail, refreshUser, logout }}>{children}</AuthContext.Provider>
  );
}

export function useAuth() {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error("useAuth, AuthProvider içinde kullanılmalı");
  return ctx;
}
