import { Route } from '@angular/router';
import { storeScopedVendorGuard } from '../inventory-pricing/store-scoped-vendor.guard';
import { BankDetailsComponent } from './bank-details.component';

export const VENDOR_PAYOUTS_ROUTES: Route[] = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [storeScopedVendorGuard],
    component: BankDetailsComponent,
  },
  {
    path: ':storeId',
    canActivate: [storeScopedVendorGuard],
    component: BankDetailsComponent,
  },
];
