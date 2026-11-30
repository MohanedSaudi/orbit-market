import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  OnInit,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { AuthService, ORBIT_AUTH_CONFIG } from '@orbit-web/shared/auth';
import {
  IdentityApiClient,
  UserProfileDto,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import {
  AccountTranslationKey,
  translateAccount,
} from '../account.translations';

@Component({
  selector: 'orbit-account-profile-page',
  imports: [RouterLink],
  templateUrl: './account-profile-page.component.html',
  styleUrl: './account-profile-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountProfilePageComponent implements OnInit {
  private readonly identityApi = inject(IdentityApiClient);
  private readonly authService = inject(AuthService);
  private readonly authConfig = inject(ORBIT_AUTH_CONFIG);
  private readonly localeService = inject(LocaleService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly profile = signal<UserProfileDto | null>(null);
  protected readonly loading = signal(true);
  protected readonly errorKey = signal<AccountTranslationKey | null>(null);
  protected readonly signingOut = signal(false);

  protected readonly mfaEnrollmentUrl = this.authConfig.mfaEnrollmentUrl;

  ngOnInit(): void {
    this.loadProfile();
  }

  protected t(key: AccountTranslationKey): string {
    return translateAccount(this.localeService.locale(), key);
  }

  protected statusLabel(status: string): string {
    const normalized = status.trim().toLowerCase();
    if (normalized === 'active') {
      return this.t('profile.statusActive');
    }
    if (normalized === 'suspended') {
      return this.t('profile.statusSuspended');
    }
    return this.t('profile.statusPending');
  }

  protected loadProfile(): void {
    this.loading.set(true);
    this.errorKey.set(null);

    this.identityApi
      .getMyProfile()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.profile.set(data);
          this.loading.set(false);
        },
        error: () => {
          this.errorKey.set('profile.loadError');
          this.loading.set(false);
        },
      });
  }

  protected signOut(): void {
    this.signingOut.set(true);
    this.authService
      .logout()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.signingOut.set(false);
          void this.router.navigateByUrl('/account/login');
        },
        error: () => {
          this.signingOut.set(false);
        },
      });
  }
}
