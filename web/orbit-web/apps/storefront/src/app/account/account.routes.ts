import { Route } from '@angular/router';
import { authGuard } from '@orbit-web/shared/auth';
import { AccountLoginPageComponent } from './account-login-page/account-login-page.component';
import { AccountProfilePageComponent } from './account-profile-page/account-profile-page.component';
import { SessionsPageComponent } from './sessions-page/sessions-page.component';

export const ACCOUNT_ROUTES: Route[] = [
  {
    path: 'login',
    component: AccountLoginPageComponent,
  },
  {
    path: 'sessions',
    canActivate: [authGuard],
    component: SessionsPageComponent,
  },
  {
    path: '',
    pathMatch: 'full',
    canActivate: [authGuard],
    component: AccountProfilePageComponent,
  },
];
