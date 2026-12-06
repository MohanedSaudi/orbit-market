import { Route } from '@angular/router';
import { roleGuard } from '@orbit-web/shared/auth';
import { AdminFinanceDashboardComponent } from './admin-finance-dashboard.component';

export const FINANCE_ROUTES: Route[] = [
  {
    path: '',
    canActivate: [roleGuard(['Finance', 'Admin'])],
    component: AdminFinanceDashboardComponent,
  },
];
