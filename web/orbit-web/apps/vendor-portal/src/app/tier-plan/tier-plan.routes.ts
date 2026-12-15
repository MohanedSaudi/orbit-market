import { Route } from '@angular/router';
import { TierPlanComponent } from './tier-plan.component';

export const TIER_PLAN_ROUTES: Route[] = [
  {
    path: '',
    component: TierPlanComponent,
  },
  {
    path: ':storeId',
    component: TierPlanComponent,
  },
];
