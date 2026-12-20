import { Route } from '@angular/router';

export const appRoutes: Route[] = [
  {
    path: 'moderation',
    loadChildren: () =>
      import('./moderation/moderation.routes').then((m) => m.MODERATION_ROUTES),
  },
  {
    path: 'finance',
    loadChildren: () =>
      import('./finance/finance.routes').then((m) => m.FINANCE_ROUTES),
  },
  {
    path: 'support',
    loadChildren: () =>
      import('./support/support.routes').then((m) => m.SUPPORT_ROUTES),
  },
  {
    path: '',
    pathMatch: 'full',
    redirectTo: 'moderation',
  },
];
