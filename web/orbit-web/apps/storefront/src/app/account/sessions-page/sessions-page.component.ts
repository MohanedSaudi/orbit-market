import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  OnInit,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { AuthStore } from '@orbit-web/shared/auth';
import {
  IdentityApiClient,
  UserSessionDto,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import {
  AccountTranslationKey,
  translateAccount,
} from '../account.translations';

@Component({
  selector: 'orbit-sessions-page',
  imports: [RouterLink],
  templateUrl: './sessions-page.component.html',
  styleUrl: './sessions-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SessionsPageComponent implements OnInit {
  private readonly identityApi = inject(IdentityApiClient);
  private readonly authStore = inject(AuthStore);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly sessions = signal<readonly UserSessionDto[]>([]);
  protected readonly loading = signal(true);
  protected readonly errorKey = signal<AccountTranslationKey | null>(null);
  protected readonly feedbackKey = signal<AccountTranslationKey | null>(null);
  protected readonly revokingSessionId = signal<string | null>(null);
  protected readonly revokingAll = signal(false);

  ngOnInit(): void {
    this.loadSessions();
  }

  protected t(key: AccountTranslationKey): string {
    return translateAccount(this.localeService.locale(), key);
  }

  protected isCurrentSession(session: UserSessionDto): boolean {
    const currentSid = this.authStore.user()?.sid;
    return Boolean(currentSid && session.keycloakSessionId === currentSid);
  }

  protected sessionStatusLabel(status: string): string {
    return status.trim().toLowerCase() === 'revoked'
      ? this.t('sessions.statusRevoked')
      : this.t('sessions.statusActive');
  }

  protected formatTimestamp(isoValue: string): string {
    const parsed = new Date(isoValue);
    if (Number.isNaN(parsed.getTime())) {
      return isoValue;
    }

    return new Intl.DateTimeFormat(this.localeService.locale(), {
      dateStyle: 'medium',
      timeStyle: 'short',
    }).format(parsed);
  }

  protected loadSessions(): void {
    this.loading.set(true);
    this.errorKey.set(null);

    this.identityApi
      .listMySessions()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.sessions.set(response.sessions);
          this.loading.set(false);
        },
        error: () => {
          this.errorKey.set('sessions.loadError');
          this.loading.set(false);
        },
      });
  }

  protected revokeSession(sessionId: string): void {
    if (this.revokingSessionId() || this.revokingAll()) {
      return;
    }

    this.revokingSessionId.set(sessionId);
    this.errorKey.set(null);
    this.feedbackKey.set(null);

    this.identityApi
      .revokeSession(sessionId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.sessions.update((items) =>
            items.filter((item) => item.sessionId !== sessionId),
          );
          this.revokingSessionId.set(null);
          this.feedbackKey.set('sessions.revokedSuccess');
        },
        error: () => {
          this.revokingSessionId.set(null);
          this.errorKey.set('sessions.revokeError');
        },
      });
  }

  protected revokeAllSessions(): void {
    if (this.revokingAll() || this.revokingSessionId()) {
      return;
    }

    this.revokingAll.set(true);
    this.errorKey.set(null);
    this.feedbackKey.set(null);

    this.identityApi
      .revokeAllSessions()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.sessions.set([]);
          this.revokingAll.set(false);
          this.feedbackKey.set('sessions.revokedAllSuccess');
        },
        error: () => {
          this.revokingAll.set(false);
          this.errorKey.set('sessions.revokeError');
        },
      });
  }
}
