import { Route } from '@angular/router';

export const appRoutes: Route[] = [
  {
    path: 'moderation',
    loadChildren: () =>
      import('./moderation/moderation.routes').then((m) => m.MODERATION_ROUTES),
  },
  {
    path: '',
    pathMatch: 'full',
    redirectTo: 'moderation',
  },
];
