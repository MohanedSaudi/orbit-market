import { Route } from '@angular/router';
import { storeScopedVendorGuard } from '../inventory-pricing/store-scoped-vendor.guard';
import { TierPlanComponent } from './tier-plan.component';

export const TIER_PLAN_ROUTES: Route[] = [
  {
    path: '',
    canActivate: [storeScopedVendorGuard],
    component: TierPlanComponent,
  },
  {
    path: ':storeId',
    canActivate: [storeScopedVendorGuard],
    component: TierPlanComponent,
  },
];
