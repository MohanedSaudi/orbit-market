import { Route } from '@angular/router';
import { storeScopedVendorGuard } from '../inventory-pricing/store-scoped-vendor.guard';
import { ProductEditorComponent } from './product-editor.component';

export const CATALOG_ROUTES: Route[] = [
  {
    path: 'stores/:storeId/products/new',
    canActivate: [storeScopedVendorGuard],
    component: ProductEditorComponent,
  },
  {
    path: 'stores/:storeId/products/:productId',
    canActivate: [storeScopedVendorGuard],
    component: ProductEditorComponent,
  },
  {
    path: '',
    canActivate: [storeScopedVendorGuard],
    component: ProductEditorComponent,
  },
];
