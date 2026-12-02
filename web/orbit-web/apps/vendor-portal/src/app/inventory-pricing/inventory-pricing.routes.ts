import { Route } from '@angular/router';
import { InventoryPricingComponent } from './inventory-pricing.component';
import { storeScopedVendorGuard } from './store-scoped-vendor.guard';

export const INVENTORY_PRICING_ROUTES: Route[] = [
  {
    path: '',
    canActivate: [storeScopedVendorGuard],
    component: InventoryPricingComponent,
  },
];
