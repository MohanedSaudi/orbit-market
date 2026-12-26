import { Route } from '@angular/router';
import { PortalAuthFallbackComponent } from '@orbit-web/shared/auth';

export const appRoutes: Route[] = [
  {
    path: 'account/login',
    component: PortalAuthFallbackComponent,
    data: { mode: 'login' },
  },
  {
    path: 'account',
    component: PortalAuthFallbackComponent,
    data: { mode: 'unauthorized' },
  },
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
    path: 'inventory-pricing',
    loadChildren: () =>
      import('./inventory-pricing/inventory-pricing.routes').then(
        (m) => m.INVENTORY_PRICING_ROUTES,
      ),
  },
  {
    path: 'orders',
    loadChildren: () =>
      import('./orders/vendor-orders.routes').then(
        (m) => m.VENDOR_ORDERS_ROUTES,
      ),
  },
  {
    path: 'returns',
    loadChildren: () =>
      import('./returns/vendor-returns.routes').then(
        (m) => m.VENDOR_RETURNS_ROUTES,
      ),
  },
  {
    path: 'dashboard',
    loadChildren: () =>
      import('./dashboard/dashboard.routes').then(
        (m) => m.VENDOR_DASHBOARD_ROUTES,
      ),
  },
  {
    path: 'payouts',
    loadChildren: () =>
      import('./payouts/payouts.routes').then((m) => m.VENDOR_PAYOUTS_ROUTES),
  },
  {
    path: 'promotions',
    loadChildren: () =>
      import('./promotions/promotions.routes').then((m) => m.PROMOTIONS_ROUTES),
  },
  {
    path: 'tier-plan',
    loadChildren: () =>
      import('./tier-plan/tier-plan.routes').then((m) => m.TIER_PLAN_ROUTES),
  },
  {
    path: 'ads',
    loadChildren: () => import('./ads/ads.routes').then((m) => m.ADS_ROUTES),
  },
  {
    path: '',
    pathMatch: 'full',
    redirectTo: 'onboarding',
  },
  {
    path: '**',
    redirectTo: 'onboarding',
  },
];
