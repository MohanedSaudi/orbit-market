import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  OnInit,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '@orbit-web/shared/auth';
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { finalize } from 'rxjs';
import {
  formatUtcTimestamp,
  UUID_PATTERN,
} from '../dashboard/vendor-dashboard.models';
import { VendorPayoutsApiClient } from './vendor-payouts.api';
import {
  ChangeBankDetailsResponse,
  isStepUpChallengeError,
} from './vendor-payouts.models';
import {
  translateVendorPayouts,
  VendorPayoutsTranslationKey,
} from './vendor-payouts.translations';

@Component({
  selector: 'orbit-vendor-bank-details',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './bank-details.component.html',
  styleUrl: './bank-details.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BankDetailsComponent implements OnInit {
  private readonly api = inject(VendorPayoutsApiClient);
  private readonly authService = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  readonly storeId = signal<string>('');
  readonly accountHolderName = signal<string>('');
  readonly bankName = signal<string>('');
  readonly iban = signal<string>('');
  readonly swiftBic = signal<string>('');
  readonly currencyCode = signal<string>('EGP');

  readonly submitting = signal<boolean>(false);
  readonly stepUpRequired = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);
  readonly savedDetails = signal<ChangeBankDetailsResponse | null>(null);

  ngOnInit(): void {
    const resolved =
      this.route.snapshot.paramMap.get('storeId')?.trim() ||
      this.route.snapshot.queryParamMap.get('storeId')?.trim() ||
      '';
    if (resolved) {
      this.storeId.set(resolved);
    }
  }

  t(key: VendorPayoutsTranslationKey): string {
    return translateVendorPayouts(this.locale(), key);
  }

  timestamp(isoUtc: string): string {
    return formatUtcTimestamp(isoUtc, this.locale());
  }

  onFieldInput(
    field:
      | 'storeId'
      | 'accountHolderName'
      | 'bankName'
      | 'iban'
      | 'swiftBic'
      | 'currencyCode',
    event: Event,
  ): void {
    const value = (event.target as HTMLInputElement | HTMLSelectElement).value;
    this.errorMessage.set(null);
    if (field === 'storeId') {
      this.storeId.set(value);
    } else if (field === 'accountHolderName') {
      this.accountHolderName.set(value);
    } else if (field === 'bankName') {
      this.bankName.set(value);
    } else if (field === 'iban') {
      this.iban.set(value);
    } else if (field === 'swiftBic') {
      this.swiftBic.set(value);
    } else {
      this.currencyCode.set(value);
    }
  }

  triggerStepUp(): void {
    this.authService.login({
      acrValues: '2',
      maxAge: 300,
    });
  }

  submitBankDetails(): void {
    if (this.submitting()) {
      return;
    }

    const storeId = this.storeId().trim();
    const accountHolderName = this.accountHolderName().trim();
    const bankName = this.bankName().trim();
    const rawIban = this.iban().trim();
    const normalizedIban = rawIban.replace(/[\s-]+/g, '');
    const swift = this.swiftBic().trim();
    const currencyCode = this.currencyCode().trim().toUpperCase();

    if (
      !UUID_PATTERN.test(storeId) ||
      !accountHolderName ||
      !bankName ||
      normalizedIban.length < 15 ||
      normalizedIban.length > 34 ||
      currencyCode.length !== 3
    ) {
      this.errorMessage.set(this.t('payouts.validationError'));
      return;
    }

    this.submitting.set(true);
    this.errorMessage.set(null);
    this.stepUpRequired.set(false);

    this.api
      .changeBankDetails(storeId, {
        accountHolderName,
        bankName,
        iban: rawIban,
        swiftBic: swift.length > 0 ? swift : null,
        currencyCode,
      })
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (response) => {
          this.savedDetails.set(response);
          this.iban.set('');
          this.stepUpRequired.set(false);
        },
        error: (err: unknown) => {
          if (isStepUpChallengeError(err)) {
            this.stepUpRequired.set(true);
            return;
          }
          const problem = extractProblemDetails(err);
          this.errorMessage.set(
            problem?.detail ??
              problem?.title ??
              this.t('payouts.errorFallback'),
          );
        },
      });
  }
}
