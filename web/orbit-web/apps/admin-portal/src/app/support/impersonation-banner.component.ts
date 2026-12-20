import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  OnInit,
} from '@angular/core';
import { LocaleService } from '@orbit-web/shared/i18n';
import { ImpersonationStore } from './impersonation.store';
import {
  ImpersonationTranslationKey,
  translateImpersonation,
} from './impersonation.translations';

@Component({
  selector: 'orbit-impersonation-banner',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (store.session(); as active) {
      <div
        class="imp-banner"
        role="status"
        aria-live="polite"
        data-testid="impersonation-banner"
      >
        <div class="imp-banner__info">
          <strong class="imp-banner__badge">{{ t('imp.bannerBadge') }}</strong>
          <span>
            {{ t('imp.buyerLabel') }}:
            <strong>{{ buyerLabel() }}</strong>
          </span>
          <span>
            {{ t('imp.actorLabel') }}:
            <strong>{{ active.actorId }}</strong>
          </span>
          @if (active.expiresAt) {
            <span>{{ t('imp.expiresLabel') }}: {{ active.expiresAt }}</span>
          }
        </div>
        <button
          type="button"
          class="imp-banner__exit"
          data-testid="exit-impersonation-btn"
          [disabled]="store.busy()"
          (click)="exit()"
        >
          {{ store.busy() ? t('imp.exiting') : t('imp.exitBtn') }}
        </button>
      </div>
    }
  `,
  styles: `
    .imp-banner {
      position: sticky;
      inset-block-start: 0;
      z-index: 100;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 0.75rem;
      padding-block: 0.625rem;
      padding-inline: 1.5rem;
      background-color: #92400e;
      color: #fffbeb;
      border-block-end: 2px solid #f59e0b;
      font-size: 0.875rem;
    }
    .imp-banner__info {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.875rem;
    }
    .imp-banner__badge {
      padding-block: 0.125rem;
      padding-inline: 0.5rem;
      border-radius: 0.25rem;
      background-color: #fef3c7;
      color: #78350f;
    }
    .imp-banner__exit {
      padding-block: 0.375rem;
      padding-inline: 0.875rem;
      border: 1px solid #fef3c7;
      border-radius: 0.375rem;
      background-color: #78350f;
      color: #fffbeb;
      font: inherit;
      font-weight: 600;
      cursor: pointer;
    }
    .imp-banner__exit:focus-visible {
      outline: 2px solid #fef3c7;
      outline-offset: 2px;
    }
    .imp-banner__exit:disabled {
      opacity: 0.7;
      cursor: not-allowed;
    }
  `,
})
export class ImpersonationBannerComponent implements OnInit {
  protected readonly store = inject(ImpersonationStore);
  private readonly localeService = inject(LocaleService);

  protected readonly buyerLabel = computed(() => {
    const s = this.store.session();
    if (!s) {
      return '';
    }
    return s.subjectDisplayName || s.subjectEmail || s.subjectId;
  });

  ngOnInit(): void {
    this.store.hydrate();
  }

  protected t(key: ImpersonationTranslationKey): string {
    return translateImpersonation(this.localeService.locale(), key);
  }

  protected exit(): void {
    void this.store.stop(this.t('imp.stopError'));
  }
}
