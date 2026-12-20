import { Route } from '@angular/router';
import { ProductReviewsPageComponent } from './product-reviews-page.component';

export const REVIEWS_ROUTES: Route[] = [
  {
    path: 'products/:productId',
    component: ProductReviewsPageComponent,
  },
  {
    path: '',
    component: ProductReviewsPageComponent,
  },
];
