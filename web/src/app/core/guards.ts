import { inject } from '@angular/core';
import { CanActivateFn } from '@angular/router';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { map } from 'rxjs';

/** Sends anonymous visitors to Keycloak and brings them back to the page they asked for. */
export const authGuard: CanActivateFn = (_route, state) => {
  const oidc = inject(OidcSecurityService);
  return oidc.isAuthenticated$.pipe(
    map(({ isAuthenticated }) => {
      if (!isAuthenticated) {
        sessionStorage.setItem('returnUrl', state.url);
        oidc.authorize();
      }
      return isAuthenticated;
    }),
  );
};
