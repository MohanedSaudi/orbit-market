import { Route } from '@angular/router';

export const SUPPORT_ROUTES: Route[] = [
  {
    path: '',
    loadComponent: () =>
      import('./impersonation-launcher.component').then(
        (m) => m.ImpersonationLauncherComponent,
      ),
  },
];
