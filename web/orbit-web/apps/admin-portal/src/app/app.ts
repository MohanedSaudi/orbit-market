import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { LocaleService } from '@orbit-web/shared/i18n';
import { PortalShell } from '@orbit-web/shared/ui';
import { AdminNavTranslationKey, translateAdminNav } from './app.translations';
import { ImpersonationBannerComponent } from './support/impersonation-banner.component';

interface AdminNavItem {
  readonly path: string;
  readonly labelKey: AdminNavTranslationKey;
  readonly testId: string;
}

@Component({
  imports: [
    ImpersonationBannerComponent,
    PortalShell,
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
  ],
  selector: 'orbit-root',
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  private readonly localeService = inject(LocaleService);

  protected readonly navItems: readonly AdminNavItem[] = [
    {
      path: '/moderation',
      labelKey: 'nav.moderation',
      testId: 'admin-nav-moderation',
    },
    {
      path: '/finance',
      labelKey: 'nav.finance',
      testId: 'admin-nav-finance',
    },
    {
      path: '/support',
      labelKey: 'nav.support',
      testId: 'admin-nav-support',
    },
  ];

  protected t(key: AdminNavTranslationKey): string {
    return translateAdminNav(this.localeService.locale(), key);
  }
}
