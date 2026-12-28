import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

const BFF_PREFIX = '/bff/';
const ABSOLUTE_URL_PATTERN = /^[a-zA-Z][a-zA-Z\d+\-.]*:/;

export interface BffRequestOptions {
  readonly headers?: HttpHeaders | Record<string, string | string[]>;
}

@Injectable({ providedIn: 'root' })
export class BffHttpClient {
  private readonly http = inject(HttpClient);

  get<T>(path: string, params?: HttpParams): Observable<T> {
    return this.http.get<T>(this.resolveBffUrl(path), {
      params,
      withCredentials: true,
    });
  }

  post<TResponse, TBody = unknown>(
    path: string,
    body: TBody,
    options?: BffRequestOptions,
  ): Observable<TResponse> {
    return this.http.post<TResponse>(this.resolveBffUrl(path), body, {
      headers: options?.headers,
      withCredentials: true,
    });
  }

  put<TResponse, TBody = unknown>(
    path: string,
    body: TBody,
    options?: BffRequestOptions,
  ): Observable<TResponse> {
    return this.http.put<TResponse>(this.resolveBffUrl(path), body, {
      headers: options?.headers,
      withCredentials: true,
    });
  }

  delete<TResponse = void>(
    path: string,
    body?: unknown,
    options?: BffRequestOptions,
  ): Observable<TResponse> {
    return this.http.delete<TResponse>(this.resolveBffUrl(path), {
      body,
      headers: options?.headers,
      withCredentials: true,
    });
  }

  private resolveBffUrl(path: string): string {
    const trimmed = path.trim();
    if (ABSOLUTE_URL_PATTERN.test(trimmed) || trimmed.startsWith('//')) {
      throw new Error(
        `Invalid BFF path "${path}". All HTTP requests must be relative to /bff/.`,
      );
    }

    if (trimmed.startsWith(BFF_PREFIX)) {
      return trimmed;
    }

    const normalized = trimmed.replace(/^\/+/, '');
    return `${BFF_PREFIX}${normalized}`;
  }
}
