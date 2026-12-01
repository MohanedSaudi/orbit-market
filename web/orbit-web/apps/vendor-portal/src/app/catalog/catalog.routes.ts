import { Route } from '@angular/router';
import { ProductEditorComponent } from './product-editor.component';

export const CATALOG_ROUTES: Route[] = [
  {
    path: '',
    component: ProductEditorComponent,
  },
];
