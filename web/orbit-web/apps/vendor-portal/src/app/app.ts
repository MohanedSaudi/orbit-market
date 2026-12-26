import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { LocaleService } from '@orbit-web/shared/i18n';
import { PortalShell } from '@orbit-web/shared/ui';
import {
  translateVendorNav,
  VendorNavTranslationKey,
} from './app.translations';

interface VendorNavItem {
  readonly path: string;
  readonly labelKey: VendorNavTranslationKey;
  readonly testId: string;
}

@Component({
  imports: [PortalShell, RouterLink, RouterLinkActive, RouterOutlet],
  selector: 'orbit-root',
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  private readonly localeService = inject(LocaleService);

  protected readonly navItems: readonly VendorNavItem[] = [
    {
      path: '/onboarding',
      labelKey: 'nav.onboarding',
      testId: 'vendor-nav-onboarding',
    },
    {
      path: '/dashboard',
      labelKey: 'nav.dashboard',
      testId: 'vendor-nav-dashboard',
    },
    {
      path: '/catalog',
      labelKey: 'nav.catalog',
      testId: 'vendor-nav-catalog',
    },
    {
      path: '/inventory-pricing',
      labelKey: 'nav.inventoryPricing',
      testId: 'vendor-nav-inventory-pricing',
    },
    {
      path: '/orders',
      labelKey: 'nav.orders',
      testId: 'vendor-nav-orders',
    },
    {
      path: '/returns',
      labelKey: 'nav.returns',
      testId: 'vendor-nav-returns',
    },
    {
      path: '/payouts',
      labelKey: 'nav.payouts',
      testId: 'vendor-nav-payouts',
    },
    {
      path: '/promotions',
      labelKey: 'nav.promotions',
      testId: 'vendor-nav-promotions',
    },
    {
      path: '/tier-plan',
      labelKey: 'nav.tierPlan',
      testId: 'vendor-nav-tier-plan',
    },
    {
      path: '/ads',
      labelKey: 'nav.ads',
      testId: 'vendor-nav-ads',
    },
  ];

  protected t(key: VendorNavTranslationKey): string {
    return translateVendorNav(this.localeService.locale(), key);
  }
}
