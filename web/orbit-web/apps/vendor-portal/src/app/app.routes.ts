import { Route } from '@angular/router';

export const appRoutes: Route[] = [
  {
    path: 'onboarding',
    loadChildren: () =>
      import('./onboarding/onboarding.routes').then((m) => m.ONBOARDING_ROUTES),
  },
  {
    path: 'catalog',
    loadChildren: () =>
      import('./catalog/catalog.routes').then((m) => m.CATALOG_ROUTES),
  },
  {
    path: '',
    pathMatch: 'full',
    redirectTo: 'onboarding',
  },
];
