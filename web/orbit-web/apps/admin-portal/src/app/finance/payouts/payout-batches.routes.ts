import { Route } from '@angular/router';
import { roleGuard } from '@orbit-web/shared/auth';
import { PayoutBatchesComponent } from './payout-batches.component';

export const PAYOUT_BATCHES_ROUTES: Route[] = [
  {
    path: '',
    canActivate: [roleGuard(['Finance', 'Admin'])],
    component: PayoutBatchesComponent,
  },
];
