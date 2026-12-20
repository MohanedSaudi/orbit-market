import { Route } from '@angular/router';

export const appRoutes: Route[] = [
  {
    path: 'account',
    loadChildren: () =>
      import('./account/account.routes').then((m) => m.ACCOUNT_ROUTES),
  },
  {
    path: 'cart',
    loadChildren: () => import('./cart/cart.routes').then((m) => m.CART_ROUTES),
  },
  {
    path: 'checkout',
    loadChildren: () =>
      import('./checkout/checkout.routes').then((m) => m.CHECKOUT_ROUTES),
  },
  {
    path: 'orders',
    loadChildren: () =>
      import('./orders/orders.routes').then((m) => m.ORDERS_ROUTES),
  },
  {
    path: 'returns',
    loadChildren: () =>
      import('./returns/returns.routes').then((m) => m.RETURNS_ROUTES),
  },
  {
    path: 'reviews',
    loadChildren: () =>
      import('./reviews/reviews.routes').then((m) => m.REVIEWS_ROUTES),
  },
  {
    path: '',
    loadChildren: () =>
      import('./catalog/catalog.routes').then((m) => m.CATALOG_ROUTES),
  },
];
