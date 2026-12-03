import { Route } from '@angular/router';
import { CartPageComponent } from './cart-page.component';

export const CART_ROUTES: Route[] = [
  {
    path: '',
    pathMatch: 'full',
    component: CartPageComponent,
  },
];
