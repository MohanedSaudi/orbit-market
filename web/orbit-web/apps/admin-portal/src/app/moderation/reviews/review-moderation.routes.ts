import { Route } from '@angular/router';
import { roleGuard } from '@orbit-web/shared/auth';
import { ReviewModerationQueueComponent } from './review-moderation-queue.component';

export const REVIEW_MODERATION_ROUTES: Route[] = [
  {
    path: '',
    canActivate: [roleGuard(['Admin', 'Moderator'])],
    component: ReviewModerationQueueComponent,
  },
];
