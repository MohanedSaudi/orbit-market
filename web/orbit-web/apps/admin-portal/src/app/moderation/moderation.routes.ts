import { Route } from '@angular/router';
import { roleGuard } from '@orbit-web/shared/auth';
import { AdminModerationQueueComponent } from './admin-moderation-queue.component';

const MODERATION_ROLES = ['Admin', 'Moderator'] as const;

export const MODERATION_ROUTES: Route[] = [
  {
    path: 'reviews',
    canActivate: [roleGuard(MODERATION_ROLES)],
    loadChildren: () =>
      import('./reviews/review-moderation.routes').then(
        (m) => m.REVIEW_MODERATION_ROUTES,
      ),
  },
  {
    path: '',
    canActivate: [roleGuard(MODERATION_ROLES)],
    component: AdminModerationQueueComponent,
  },
];
