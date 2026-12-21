import { Route } from '@angular/router';
import { AdsManagerComponent } from './ads-manager.component';

export const ADS_ROUTES: Route[] = [
  {
    path: '',
    component: AdsManagerComponent,
  },
  {
    path: ':storeId',
    component: AdsManagerComponent,
  },
];
