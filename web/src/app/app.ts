import { Component, effect, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { Roles } from './config';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  protected readonly auth = inject(AuthService);
  protected readonly isCustodian = this.auth.hasRole(Roles.Custodian);

  constructor() {
    // After the redirect back from Keycloak the library has already consumed ?code=..., so the only trace of where the
    // visitor was going is what the guard stored: go there once the session is established.
    const router = inject(Router);
    effect(() => {
      const returnUrl = sessionStorage.getItem('returnUrl');
      if (this.auth.isAuthenticated() && returnUrl) {
        sessionStorage.removeItem('returnUrl');
        router.navigateByUrl(returnUrl);
      }
    });
  }
}
