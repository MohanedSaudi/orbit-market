import { Route } from '@angular/router';
import { authGuard } from '@orbit-web/shared/auth';
import { CheckoutPageComponent } from './checkout-page.component';
import { CheckoutReturnComponent } from './checkout-return.component';

export const CHECKOUT_ROUTES: Route[] = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [authGuard],
    component: CheckoutPageComponent,
  },
  {
    path: 'return',
    canActivate: [authGuard],
    component: CheckoutReturnComponent,
  },
  {
    path: 'status/:orderGroupId',
    canActivate: [authGuard],
    component: CheckoutReturnComponent,
  },
];
