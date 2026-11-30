import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { AuthService, sanitizeLocalReturnUrl } from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import {
  AccountTranslationKey,
  translateAccount,
} from '../account.translations';

@Component({
  selector: 'orbit-account-login-page',
  templateUrl: './account-login-page.component.html',
  styleUrl: './account-login-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountLoginPageComponent {
  private readonly authService = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);

  protected t(key: AccountTranslationKey): string {
    return translateAccount(this.localeService.locale(), key);
  }

  protected signIn(): void {
    const returnUrl = sanitizeLocalReturnUrl(
      this.route.snapshot.queryParamMap.get('returnUrl') ?? '/account',
    );
    this.authService.login({ returnUrl });
  }

  protected register(): void {
    const returnUrl = sanitizeLocalReturnUrl(
      this.route.snapshot.queryParamMap.get('returnUrl') ?? '/account',
    );
    this.authService.login({ returnUrl });
  }
}
