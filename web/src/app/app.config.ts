import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { authInterceptor, provideAuth, withAppInitializerAuthCheck } from 'angular-auth-oidc-client';
import { authConfig } from './config';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    // The interceptor adds the access token to calls under /api and to nothing else.
    provideHttpClient(withInterceptors([authInterceptor()])),
    provideAuth(
      {
        config: {
          authority: authConfig.authority,
          clientId: authConfig.clientId,
          scope: authConfig.scope,
          responseType: 'code', // authorization code + PKCE
          redirectUrl: window.location.origin,
          postLogoutRedirectUri: window.location.origin,
          silentRenew: true,
          useRefreshToken: true,
          secureRoutes: ['/api/'],
        },
      },
      withAppInitializerAuthCheck(),
    ),
  ],
};
