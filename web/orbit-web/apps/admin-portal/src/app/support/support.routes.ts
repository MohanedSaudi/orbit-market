import { Route } from '@angular/router';
import { roleGuard } from '@orbit-web/shared/auth';

export const SUPPORT_ROUTES: Route[] = [
  {
    path: '',
    canActivate: [
      roleGuard(['Support', 'SupportAgent', 'SeniorSupport', 'Admin']),
    ],
    loadComponent: () =>
      import('./impersonation-launcher.component').then(
        (m) => m.ImpersonationLauncherComponent,
      ),
  },
];
