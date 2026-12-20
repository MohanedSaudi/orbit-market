import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { LocaleService } from '@orbit-web/shared/i18n';
import { ImpersonationStore } from './impersonation.store';
import {
  ImpersonationTranslationKey,
  translateImpersonation,
} from './impersonation.translations';

const UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

@Component({
  selector: 'orbit-impersonation-launcher',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="imp-card">
      <h2>{{ t('imp.title') }}</h2>
      <p class="imp-muted">{{ t('imp.subtitle') }}</p>

      @if (store.session(); as active) {
        <div class="imp-active">
          <strong>{{ t('imp.activeCardTitle') }}</strong>
          <p>
            {{ t('imp.buyerLabel') }}:
            {{
              active.subjectDisplayName ||
                active.subjectEmail ||
                active.subjectId
            }}
          </p>
          <p>{{ t('imp.actorLabel') }}: {{ active.actorId }}</p>
          @if (active.reason) {
            <p>{{ t('imp.reasonBadge') }}: {{ active.reason }}</p>
          }
          <button
            type="button"
            class="imp-btn imp-btn--secondary"
            [disabled]="store.busy()"
            (click)="exit()"
          >
            {{ store.busy() ? t('imp.exiting') : t('imp.exitBtn') }}
          </button>
        </div>
      } @else {
        <div class="imp-field">
          <label for="target-user-id">{{ t('imp.targetIdLabel') }}</label>
          <input
            id="target-user-id"
            type="text"
            class="imp-input"
            data-testid="target-user-id-input"
            [placeholder]="t('imp.targetIdPlaceholder')"
            [value]="targetUserId()"
            (input)="onTargetInput($event)"
          />
        </div>
        <button
          type="button"
          class="imp-btn"
          data-testid="open-impersonation-dialog-btn"
          (click)="openDialog()"
        >
          {{ t('imp.launchBtn') }}
        </button>
      }

      @if (!dialogOpen() && activeError()) {
        <p class="imp-error" role="alert">{{ activeError() }}</p>
      }
    </section>

    @if (dialogOpen()) {
      <div class="imp-backdrop">
        <div
          class="imp-dialog"
          role="dialog"
          aria-modal="true"
          aria-labelledby="impersonation-dialog-title"
          (keydown.escape)="closeDialog()"
        >
          <h3 id="impersonation-dialog-title">{{ t('imp.dialogTitle') }}</h3>
          <p class="imp-muted">{{ t('imp.dialogGuidance') }}</p>

          <div class="imp-field">
            <label for="imp-reason">{{ t('imp.reasonLabel') }}</label>
            <textarea
              #reasonInput
              id="imp-reason"
              rows="3"
              maxlength="500"
              class="imp-input"
              data-testid="impersonation-reason-input"
              [placeholder]="t('imp.reasonPlaceholder')"
              [value]="reason()"
              (input)="onReasonInput($event)"
            ></textarea>
            <span class="imp-muted">{{ reason().trim().length }}/500</span>
          </div>

          <div class="imp-field">
            <label for="imp-duration">{{ t('imp.durationLabel') }}</label>
            <input
              id="imp-duration"
              type="number"
              min="1"
              max="30"
              class="imp-input"
              data-testid="impersonation-duration-input"
              [value]="durationMinutes()"
              (input)="onDurationInput($event)"
            />
          </div>

          @if (activeError()) {
            <p class="imp-error" role="alert">{{ activeError() }}</p>
          }

          <div class="imp-actions">
            <button
              type="button"
              class="imp-btn imp-btn--secondary"
              [disabled]="store.busy()"
              (click)="closeDialog()"
            >
              {{ t('imp.cancelBtn') }}
            </button>
            <button
              type="button"
              class="imp-btn"
              data-testid="confirm-impersonation-btn"
              [disabled]="store.busy()"
              (click)="confirmStart()"
            >
              {{ store.busy() ? t('imp.starting') : t('imp.confirmBtn') }}
            </button>
          </div>
        </div>
      </div>
    }
  `,
  styles: `
    .imp-card {
      display: grid;
      gap: 1rem;
      max-inline-size: 38rem;
      padding-block: 1.5rem;
      padding-inline: 1.5rem;
      border: 1px solid #cbd5e1;
      border-radius: 0.5rem;
      background-color: #ffffff;
    }
    .imp-muted {
      margin-block: 0;
      color: #475569;
      font-size: 0.875rem;
    }
    .imp-field {
      display: grid;
      gap: 0.375rem;
    }
    .imp-input {
      inline-size: 100%;
      padding-block: 0.5rem;
      padding-inline: 0.75rem;
      border: 1px solid #94a3b8;
      border-radius: 0.375rem;
      font: inherit;
    }
    .imp-btn {
      justify-self: start;
      padding-block: 0.5rem;
      padding-inline: 1rem;
      border: 1px solid #0f172a;
      border-radius: 0.375rem;
      background-color: #0f172a;
      color: #ffffff;
      font: inherit;
      cursor: pointer;
    }
    .imp-btn--secondary {
      background-color: #ffffff;
      color: #0f172a;
    }
    .imp-error {
      margin-block: 0;
      color: #b91c1c;
      font-size: 0.875rem;
    }
    .imp-active {
      display: grid;
      gap: 0.375rem;
      padding-block: 1rem;
      padding-inline: 1rem;
      border-inline-start: 4px solid #f59e0b;
      background-color: #fffbeb;
    }
    .imp-backdrop {
      position: fixed;
      inset: 0;
      z-index: 200;
      display: grid;
      place-items: center;
      padding-inline: 1rem;
      background-color: rgba(15, 23, 42, 0.5);
    }
    .imp-dialog {
      display: grid;
      gap: 1rem;
      inline-size: min(100%, 30rem);
      padding-block: 1.5rem;
      padding-inline: 1.5rem;
      border-radius: 0.5rem;
      background-color: #ffffff;
    }
    .imp-actions {
      display: flex;
      justify-content: flex-end;
      gap: 0.75rem;
    }
  `,
})
export class ImpersonationLauncherComponent {
  protected readonly store = inject(ImpersonationStore);
  private readonly localeService = inject(LocaleService);
  private readonly reasonRef =
    viewChild<ElementRef<HTMLTextAreaElement>>('reasonInput');

  protected readonly targetUserId = signal('');
  protected readonly reason = signal('');
  protected readonly durationMinutes = signal(15);
  protected readonly dialogOpen = signal(false);
  protected readonly validationError = signal<string | null>(null);

  protected activeError(): string | null {
    return this.validationError() ?? this.store.error();
  }

  protected t(key: ImpersonationTranslationKey): string {
    return translateImpersonation(this.localeService.locale(), key);
  }

  protected onTargetInput(event: Event): void {
    this.targetUserId.set((event.target as HTMLInputElement).value);
    this.validationError.set(null);
  }

  protected onReasonInput(event: Event): void {
    this.reason.set((event.target as HTMLTextAreaElement).value);
    this.validationError.set(null);
  }

  protected onDurationInput(event: Event): void {
    const parsed = Number((event.target as HTMLInputElement).value);
    this.durationMinutes.set(Number.isFinite(parsed) ? parsed : 0);
    this.validationError.set(null);
  }

  protected openDialog(): void {
    this.store.clearError();
    if (!UUID_PATTERN.test(this.targetUserId().trim())) {
      this.validationError.set(this.t('imp.invalidUuid'));
      return;
    }
    this.validationError.set(null);
    this.dialogOpen.set(true);
    queueMicrotask(() => this.reasonRef()?.nativeElement.focus());
  }

  protected closeDialog(): void {
    this.dialogOpen.set(false);
    this.validationError.set(null);
    this.store.clearError();
  }

  protected async confirmStart(): Promise<void> {
    const trimmedReason = this.reason().trim();
    if (trimmedReason.length === 0) {
      this.validationError.set(this.t('imp.reasonRequired'));
      return;
    }
    if (trimmedReason.length > 500) {
      this.validationError.set(this.t('imp.reasonTooLong'));
      return;
    }
    const duration = this.durationMinutes();
    if (!Number.isInteger(duration) || duration < 1 || duration > 30) {
      this.validationError.set(this.t('imp.invalidDuration'));
      return;
    }

    this.validationError.set(null);
    const ok = await this.store.start(
      {
        targetUserId: this.targetUserId().trim(),
        reason: trimmedReason,
        durationMinutes: duration,
      },
      this.t('imp.startError'),
    );
    if (ok) {
      this.reason.set('');
      this.dialogOpen.set(false);
    }
  }

  protected exit(): void {
    void this.store.stop(this.t('imp.stopError'));
  }
}
