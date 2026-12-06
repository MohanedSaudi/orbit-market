import { Route } from '@angular/router';
import { authGuard } from '@orbit-web/shared/auth';
import { OrdersPageComponent } from './orders-page.component';

export const ORDERS_ROUTES: Route[] = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [authGuard],
    component: OrdersPageComponent,
  },
  {
    path: ':subOrderId',
    canActivate: [authGuard],
    component: OrdersPageComponent,
  },
];
