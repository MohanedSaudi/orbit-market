import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthStore } from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import { PortalShell } from '@orbit-web/shared/ui';
import {
  AccountTranslationKey,
  translateAccount,
} from './account/account.translations';

@Component({
  imports: [PortalShell, RouterLink, RouterLinkActive, RouterOutlet],
  selector: 'orbit-root',
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  private readonly localeService = inject(LocaleService);
  protected readonly authStore = inject(AuthStore);

  protected t(key: AccountTranslationKey): string {
    return translateAccount(this.localeService.locale(), key);
  }
}
