import { Route } from '@angular/router';
import { ProductEditorComponent } from './product-editor.component';

export const CATALOG_ROUTES: Route[] = [
  {
    path: 'stores/:storeId/products/new',
    component: ProductEditorComponent,
  },
  {
    path: 'stores/:storeId/products/:productId',
    component: ProductEditorComponent,
  },
  {
    path: '',
    component: ProductEditorComponent,
  },
];
