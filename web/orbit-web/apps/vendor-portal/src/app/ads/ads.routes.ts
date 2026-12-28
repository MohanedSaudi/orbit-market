import { Route } from '@angular/router';
import { storeScopedVendorGuard } from '../inventory-pricing/store-scoped-vendor.guard';
import { AdsManagerComponent } from './ads-manager.component';

export const ADS_ROUTES: Route[] = [
  {
    path: '',
    canActivate: [storeScopedVendorGuard],
    component: AdsManagerComponent,
  },
  {
    path: ':storeId',
    canActivate: [storeScopedVendorGuard],
    component: AdsManagerComponent,
  },
];
