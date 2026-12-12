import {
  ChangeDetectionStrategy,
  Component,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { ProblemDetailsResponse } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import {
  CheckoutTranslationKey,
  translateCheckout,
} from './checkout.translations';

@Component({
  selector: 'orbit-checkout-promo-code',
  templateUrl: './checkout-promo-code.component.html',
  styleUrl: './checkout-promo-code.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CheckoutPromoCodeComponent {
  private readonly localeService = inject(LocaleService);

  readonly appliedCode = input<string | null>(null);
  readonly refusalProblem = input<ProblemDetailsResponse | null>(null);
  readonly disabled = input<boolean>(false);

  readonly applyCode = output<string>();
  readonly clearCode = output<void>();

  protected readonly draftCode = signal('');

  protected onInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.draftCode.set(value);
  }

  protected onApply(): void {
    const normalized = this.draftCode().trim().toUpperCase();
    if (!normalized) {
      return;
    }
    this.applyCode.emit(normalized);
  }

  protected onClear(): void {
    this.draftCode.set('');
    this.clearCode.emit();
  }

  protected t(key: CheckoutTranslationKey): string {
    return translateCheckout(this.localeService.locale(), key);
  }
}
