import { Route } from '@angular/router';
import { authGuard } from '@orbit-web/shared/auth';
import { ReturnRequestPageComponent } from './return-request-page.component';

export const RETURNS_ROUTES: Route[] = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [authGuard],
    component: ReturnRequestPageComponent,
  },
  {
    path: ':subOrderId',
    canActivate: [authGuard],
    component: ReturnRequestPageComponent,
  },
];
