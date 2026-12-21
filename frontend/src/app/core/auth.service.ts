import { Injectable, computed, signal } from '@angular/core';
import { AuthUser, LoginResponse, UserRole } from './models';

interface StoredSession {
  accessToken: string;
  expiresAt: string;
  user: AuthUser;
}

const STORAGE_KEY = 'chubb.claims.session';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly sessionState = signal<StoredSession | null>(this.readSession());

  readonly session = this.sessionState.asReadonly();
  readonly user = computed(() => this.sessionState()?.user ?? null);

  get token(): string | null {
    const session = this.sessionState();
    if (!session) return null;
    if (new Date(session.expiresAt).getTime() <= Date.now()) {
      this.logout();
      return null;
    }
    return session.accessToken;
  }

  setSession(response: LoginResponse): void {
    const session: StoredSession = {
      accessToken: response.accessToken,
      expiresAt: response.expiresAt,
      user: response.user,
    };
    localStorage.setItem(STORAGE_KEY, JSON.stringify(session));
    this.sessionState.set(session);
  }

  logout(): void {
    localStorage.removeItem(STORAGE_KEY);
    this.sessionState.set(null);
  }

  homeFor(role: UserRole | null | undefined): string {
    switch (role) {
      case 'CUSTOMER':
        return '/customer/dashboard';
      case 'CLAIMS_OFFICER':
        return '/officer/dashboard';
      case 'CLAIMS_MANAGER':
        return '/manager/dashboard';
      default:
        return '/login';
    }
  }

  private readSession(): StoredSession | null {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (!raw) return null;
      const parsed = JSON.parse(raw) as StoredSession;
      if (!parsed?.accessToken || !parsed?.expiresAt || !parsed?.user) return null;
      if (new Date(parsed.expiresAt).getTime() <= Date.now()) {
        localStorage.removeItem(STORAGE_KEY);
        return null;
      }
      return parsed;
    } catch {
      localStorage.removeItem(STORAGE_KEY);
      return null;
    }
  }
}
