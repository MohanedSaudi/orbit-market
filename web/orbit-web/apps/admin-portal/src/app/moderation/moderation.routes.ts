import { Route } from '@angular/router';
import { AdminModerationQueueComponent } from './admin-moderation-queue.component';

export const MODERATION_ROUTES: Route[] = [
  {
    path: 'reviews',
    loadChildren: () =>
      import('./reviews/review-moderation.routes').then(
        (m) => m.REVIEW_MODERATION_ROUTES,
      ),
  },
  {
    path: '',
    component: AdminModerationQueueComponent,
  },
];
