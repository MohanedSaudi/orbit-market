import { Route } from '@angular/router';
import { AdminModerationQueueComponent } from './admin-moderation-queue.component';

export const MODERATION_ROUTES: Route[] = [
  {
    path: '',
    component: AdminModerationQueueComponent,
  },
];
