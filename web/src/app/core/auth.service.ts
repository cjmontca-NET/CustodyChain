import { Injectable, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { of, switchMap } from 'rxjs';
import { Role } from '../config';

interface AccessTokenClaims {
  preferred_username?: string;
  roles?: string[];
}

/**
 * The signed-in user as signals. Authorization is decided by the API; the roles read here only decide what the UI
 * offers (a hidden button is a courtesy, a 403 is the rule).
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly oidc = inject(OidcSecurityService);

  readonly isAuthenticated = toSignal(this.oidc.isAuthenticated$.pipe(switchMap((r) => of(r.isAuthenticated))), {
    initialValue: false,
  });

  private readonly claims = toSignal(
    this.oidc.isAuthenticated$.pipe(
      switchMap((r) => (r.isAuthenticated ? this.oidc.getPayloadFromAccessToken() : of(null))),
    ),
    { initialValue: null as AccessTokenClaims | null },
  );

  readonly userName = computed(() => this.claims()?.preferred_username ?? null);
  readonly roles = computed<string[]>(() => this.claims()?.roles ?? []);

  hasRole(...allowed: Role[]) {
    return computed(() => this.roles().some((r) => (allowed as string[]).includes(r)));
  }

  login(): void {
    this.oidc.authorize();
  }

  logout(): void {
    this.oidc.logoff().subscribe();
  }
}
