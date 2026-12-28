import { Route } from '@angular/router';
import { storeScopedVendorGuard } from '../inventory-pricing/store-scoped-vendor.guard';
import { PromotionsPage } from './promotions-page';

export const PROMOTIONS_ROUTES: Route[] = [
  {
    path: '',
    canActivate: [storeScopedVendorGuard],
    component: PromotionsPage,
  },
];
