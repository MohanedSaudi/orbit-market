import { isPlatformBrowser } from '@angular/common';
import { DOCUMENT, inject, Injectable, PLATFORM_ID } from '@angular/core';
import { sanitizeLocalReturnUrl } from './auth.models';

@Injectable({ providedIn: 'root' })
export class BrowserNavigationService {
  private readonly document = inject(DOCUMENT);
  private readonly platformId = inject(PLATFORM_ID);

  navigateExternal(url: string): void {
    if (!isPlatformBrowser(this.platformId)) {
      return;
    }

    this.document.defaultView?.location.assign(url);
  }

  getCurrentRelativeUrl(): string {
    if (!isPlatformBrowser(this.platformId)) {
      return '/';
    }

    const location = this.document.defaultView?.location;
    if (!location) {
      return '/';
    }

    const combined = `${location.pathname}${location.search}${location.hash}`;
    return sanitizeLocalReturnUrl(combined);
  }
}
