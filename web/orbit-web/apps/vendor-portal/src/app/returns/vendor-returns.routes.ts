import { Route } from '@angular/router';
import { storeScopedVendorGuard } from '../inventory-pricing/store-scoped-vendor.guard';
import { VendorReturnsComponent } from './vendor-returns.component';

export const VENDOR_RETURNS_ROUTES: Route[] = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [storeScopedVendorGuard],
    component: VendorReturnsComponent,
  },
  {
    path: ':storeId',
    canActivate: [storeScopedVendorGuard],
    component: VendorReturnsComponent,
  },
];
