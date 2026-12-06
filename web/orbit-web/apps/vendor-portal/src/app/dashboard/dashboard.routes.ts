import { Route } from '@angular/router';
import { storeScopedVendorGuard } from '../inventory-pricing/store-scoped-vendor.guard';
import { VendorDashboardComponent } from './vendor-dashboard.component';

export const VENDOR_DASHBOARD_ROUTES: Route[] = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [storeScopedVendorGuard],
    component: VendorDashboardComponent,
  },
  {
    path: ':storeId',
    canActivate: [storeScopedVendorGuard],
    component: VendorDashboardComponent,
  },
];
