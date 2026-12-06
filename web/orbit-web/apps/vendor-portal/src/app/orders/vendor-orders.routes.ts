import { Route } from '@angular/router';
import { storeScopedVendorGuard } from '../inventory-pricing/store-scoped-vendor.guard';
import { VendorOrdersComponent } from './vendor-orders.component';

export const VENDOR_ORDERS_ROUTES: Route[] = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [storeScopedVendorGuard],
    component: VendorOrdersComponent,
  },
  {
    path: ':storeId',
    canActivate: [storeScopedVendorGuard],
    component: VendorOrdersComponent,
  },
];
