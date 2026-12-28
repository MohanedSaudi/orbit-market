import { Route } from '@angular/router';
import { authGuard } from '@orbit-web/shared/auth';
import { VendorOnboardingComponent } from './vendor-onboarding.component';

export const ONBOARDING_ROUTES: Route[] = [
  {
    path: '',
    canActivate: [authGuard],
    component: VendorOnboardingComponent,
  },
];
