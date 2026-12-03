import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  AddCartItemRequest,
  CartResponse,
  ChangeCartItemQuantityRequest,
} from './cart.models';

@Injectable({ providedIn: 'root' })
export class CartApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  getCart(): Observable<CartResponse> {
    return this.bffHttp.get<CartResponse>('api/v1/ordering/cart');
  }

  addItem(request: AddCartItemRequest): Observable<CartResponse> {
    return this.bffHttp.post<CartResponse, AddCartItemRequest>(
      'api/v1/ordering/cart/items',
      request,
    );
  }

  changeItemQuantity(
    skuId: string,
    quantity: number,
  ): Observable<CartResponse> {
    const encodedSkuId = encodeURIComponent(skuId.trim());
    return this.bffHttp.put<CartResponse, ChangeCartItemQuantityRequest>(
      `api/v1/ordering/cart/items/${encodedSkuId}`,
      { quantity },
    );
  }

  removeItem(skuId: string): Observable<CartResponse> {
    const encodedSkuId = encodeURIComponent(skuId.trim());
    return this.bffHttp.delete<CartResponse>(
      `api/v1/ordering/cart/items/${encodedSkuId}`,
    );
  }

  mergeGuestCart(): Observable<CartResponse> {
    return this.bffHttp.post<CartResponse>('api/v1/ordering/cart/merge', {});
  }
}
