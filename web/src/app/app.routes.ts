import { Routes } from '@angular/router';
import { authGuard } from './core/guards';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'case-files' },
  {
    path: 'case-files',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/case-files/case-files.page').then((m) => m.CaseFilesPage),
    title: 'Case files',
  },
  {
    path: 'case-files/:id',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/case-file/case-file.page').then((m) => m.CaseFilePage),
    title: 'Case file',
  },
  {
    path: 'evidence/:id',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/evidence/evidence.page').then((m) => m.EvidencePage),
    title: 'Evidence',
  },
  {
    path: 'inbox',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/inbox/inbox.page').then((m) => m.InboxPage),
    title: 'Proposals inbox',
  },
  // Public: verifying needs no account (anyone can check without trusting the operator).
  {
    path: 'verify',
    loadComponent: () => import('./pages/verify/verify.page').then((m) => m.VerifyPage),
    title: 'Verify',
  },
  { path: 'verify/:id', loadComponent: () => import('./pages/verify/verify.page').then((m) => m.VerifyPage), title: 'Verify' },
  { path: '**', redirectTo: 'case-files' },
];
