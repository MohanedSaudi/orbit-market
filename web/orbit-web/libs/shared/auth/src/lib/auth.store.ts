import { computed, Injectable, signal } from '@angular/core';
import { AuthStatus, BffUser } from './auth.models';

@Injectable({ providedIn: 'root' })
export class AuthStore {
  private readonly _user = signal<BffUser | null>(null);
  private readonly _status = signal<AuthStatus>('unknown');

  readonly user = this._user.asReadonly();
  readonly status = this._status.asReadonly();
  readonly isAuthenticated = computed(
    () => this._status() === 'authenticated' && this._user() !== null,
  );
  readonly isLoaded = computed(
    () =>
      this._status() === 'authenticated' ||
      this._status() === 'unauthenticated',
  );
  readonly roles = computed<readonly string[]>(() => this._user()?.roles ?? []);

  setLoading(): void {
    this._status.set('loading');
  }

  setAuthenticated(user: BffUser): void {
    this._user.set(user);
    this._status.set('authenticated');
  }

  setUnauthenticated(): void {
    this._user.set(null);
    this._status.set('unauthenticated');
  }

  hasRole(role: string): boolean {
    return this.roles().includes(role);
  }

  hasAnyRole(requiredRoles: readonly string[]): boolean {
    if (requiredRoles.length === 0) {
      return this.isAuthenticated();
    }

    const activeRoles = this.roles();
    return requiredRoles.some((role) => activeRoles.includes(role));
  }
}
