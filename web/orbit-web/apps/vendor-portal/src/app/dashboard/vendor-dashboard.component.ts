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
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { finalize } from 'rxjs';
import { VendorDashboardApiClient } from './vendor-dashboard.api';
import {
  formatMinorUnits,
  formatUtcTimestamp,
  UUID_PATTERN,
  VendorDashboardResponse,
} from './vendor-dashboard.models';
import {
  translateVendorDashboard,
  VendorDashboardTranslationKey,
} from './vendor-dashboard.translations';

@Component({
  selector: 'orbit-vendor-dashboard',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './vendor-dashboard.component.html',
  styleUrl: './vendor-dashboard.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class VendorDashboardComponent implements OnInit {
  private readonly api = inject(VendorDashboardApiClient);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  readonly storeIdInput = signal<string>('');
  readonly activeStoreId = signal<string | null>(null);
  readonly currency = signal<string>('EGP');
  readonly fromDate = signal<string>('');
  readonly toDate = signal<string>('');
  readonly loading = signal<boolean>(false);
  readonly dashboard = signal<VendorDashboardResponse | null>(null);
  readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    const resolved =
      this.route.snapshot.paramMap.get('storeId')?.trim() ||
      this.route.snapshot.queryParamMap.get('storeId')?.trim() ||
      '';
    if (resolved) {
      this.storeIdInput.set(resolved);
      if (UUID_PATTERN.test(resolved)) {
        this.loadDashboard(resolved);
      }
    }
  }

  t(key: VendorDashboardTranslationKey): string {
    return translateVendorDashboard(this.locale(), key);
  }

  money(minorUnits: number, currencyCode: string): string {
    return formatMinorUnits(minorUnits, currencyCode, this.locale());
  }

  timestamp(isoUtc: string): string {
    return formatUtcTimestamp(isoUtc, this.locale());
  }

  onInput(
    target: 'storeId' | 'currency' | 'fromDate' | 'toDate',
    event: Event,
  ): void {
    const value = (event.target as HTMLInputElement | HTMLSelectElement).value;
    if (target === 'storeId') {
      this.storeIdInput.set(value);
      this.errorMessage.set(null);
    } else if (target === 'currency') {
      this.currency.set(value);
    } else if (target === 'fromDate') {
      this.fromDate.set(value);
    } else {
      this.toDate.set(value);
    }
  }

  submitLoad(): void {
    const trimmed = this.storeIdInput().trim();
    if (!UUID_PATTERN.test(trimmed)) {
      this.errorMessage.set(this.t('dashboard.storeIdInvalid'));
      return;
    }
    this.loadDashboard(trimmed);
  }

  refresh(): void {
    const storeId = this.activeStoreId();
    if (storeId) {
      this.loadDashboard(storeId);
    }
  }

  private loadDashboard(storeId: string): void {
    this.activeStoreId.set(storeId);
    this.loading.set(true);
    this.errorMessage.set(null);

    this.api
      .getDashboard(storeId, {
        currency: this.currency(),
        fromDate: this.fromDate() || null,
        toDate: this.toDate() || null,
      })
      .pipe(
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (response) => this.dashboard.set(response),
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.errorMessage.set(
            problem?.detail ??
              problem?.title ??
              this.t('dashboard.errorFallback'),
          );
        },
      });
  }
}
