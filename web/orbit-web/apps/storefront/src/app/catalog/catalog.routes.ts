import { Route } from '@angular/router';
import { CatalogSearchComponent } from './catalog-search.component';
import { ProductDetailComponent } from './product-detail.component';

export const CATALOG_ROUTES: Route[] = [
  {
    path: '',
    pathMatch: 'full',
    component: CatalogSearchComponent,
  },
  {
    path: 'listings/:listingId',
    component: ProductDetailComponent,
  },
];
