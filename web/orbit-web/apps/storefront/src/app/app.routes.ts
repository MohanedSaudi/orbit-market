import { Route } from '@angular/router';

export const appRoutes: Route[] = [
  {
    path: 'account',
    loadChildren: () =>
      import('./account/account.routes').then((m) => m.ACCOUNT_ROUTES),
  },
  {
    path: '',
    loadChildren: () =>
      import('./catalog/catalog.routes').then((m) => m.CATALOG_ROUTES),
  },
];
