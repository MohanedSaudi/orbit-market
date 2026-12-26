import { DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  OnInit,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { FinanceApiClient } from './finance-api.client';
import { ReconciliationRunDto, TrialBalanceDto } from './finance.models';
import {
  FinanceTranslationKey,
  translateFinance,
} from './finance.translations';

const THREE_DECIMAL_CURRENCIES = new Set(['BHD', 'JOD', 'KWD', 'OMR', 'TND']);
const ZERO_DECIMAL_CURRENCIES = new Set(['JPY', 'KRW']);

function currencyMinorDigits(currencyCode: string | null | undefined): number {
  const normalized = (currencyCode || 'EGP').trim().toUpperCase();
  if (THREE_DECIMAL_CURRENCIES.has(normalized)) {
    return 3;
  }
  if (ZERO_DECIMAL_CURRENCIES.has(normalized)) {
    return 0;
  }
  return 2;
}

function defaultDateIso(offsetDays = 0): string {
  const date = new Date(Date.now() + offsetDays * 86_400_000);
  return date.toISOString().slice(0, 10);
}

function escapeCsvCell(value: string): string {
  if (/[",\r\n]/.test(value)) {
    return `"${value.replace(/"/g, '""')}"`;
  }
  return value;
}

@Component({
  selector: 'orbit-admin-finance-dashboard',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './admin-finance-dashboard.component.html',
  styleUrl: './admin-finance-dashboard.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminFinanceDashboardComponent implements OnInit {
  private readonly financeApi = inject(FinanceApiClient);
  private readonly localeService = inject(LocaleService);
  private readonly document = inject(DOCUMENT);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  readonly asOfDate = signal(defaultDateIso(0));
  readonly trialBalanceCurrency = signal('EGP');
  readonly trialBalance = signal<TrialBalanceDto | null>(null);
  readonly trialBalanceLoading = signal(false);
  readonly trialBalanceError = signal<string | null>(null);

  readonly isBalanced = computed(() => {
    const tb = this.trialBalance();
    return (
      tb !== null && tb.totalDebitsMinorUnits === tb.totalCreditsMinorUnits
    );
  });

  readonly reportDate = signal(defaultDateIso(-1));
  readonly reconciliationCurrency = signal('EGP');
  readonly providerFilter = signal('');
  readonly reconciliation = signal<ReconciliationRunDto | null>(null);
  readonly reconciliationLoading = signal(false);
  readonly reconciliationError = signal<string | null>(null);

  ngOnInit(): void {
    this.loadTrialBalance();
    this.loadReconciliation();
  }

  t(key: FinanceTranslationKey): string {
    return translateFinance(this.locale(), key);
  }

  formatMinorUnits(minorUnits: number, currencyCode = 'EGP'): string {
    const decimals = currencyMinorDigits(currencyCode);
    const amount = minorUnits / 10 ** decimals;
    return amount.toLocaleString(
      this.locale() === 'ar-EG' ? 'ar-EG' : 'en-US',
      { minimumFractionDigits: decimals, maximumFractionDigits: decimals },
    );
  }

  loadTrialBalance(): void {
    this.trialBalanceLoading.set(true);
    this.trialBalanceError.set(null);
    const asOfIso = `${this.asOfDate()}T23:59:59Z`;

    this.financeApi
      .getTrialBalance(asOfIso, this.trialBalanceCurrency())
      .subscribe({
        next: (tb) => {
          this.trialBalance.set(tb);
          this.trialBalanceLoading.set(false);
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.trialBalanceError.set(
            problem?.detail ?? this.t('finance.trialBalanceLoadError'),
          );
          this.trialBalanceLoading.set(false);
        },
      });
  }

  loadReconciliation(): void {
    this.reconciliationLoading.set(true);
    this.reconciliationError.set(null);

    this.financeApi
      .getReconciliationReport(
        this.reportDate(),
        this.reconciliationCurrency(),
        this.providerFilter(),
      )
      .subscribe({
        next: (run) => {
          this.reconciliation.set(run);
          this.reconciliationLoading.set(false);
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.reconciliation.set(null);
          this.reconciliationError.set(
            problem?.detail ?? this.t('finance.reconciliationLoadError'),
          );
          this.reconciliationLoading.set(false);
        },
      });
  }

  buildTrialBalanceCsv(tb: TrialBalanceDto): string {
    const decimals = currencyMinorDigits(tb.currencyCode);
    const divisor = 10 ** decimals;
    const formatAmount = (minorUnits: number) =>
      (minorUnits / divisor).toFixed(decimals);
    const header = 'Account Code,Account Name,Account Type,Debits,Credits';
    const rows = tb.lines.map((line) =>
      [
        escapeCsvCell(line.accountCode),
        escapeCsvCell(line.accountName),
        escapeCsvCell(line.accountType),
        formatAmount(line.totalDebitsMinorUnits),
        formatAmount(line.totalCreditsMinorUnits),
      ].join(','),
    );
    const totals = `Totals,,,${formatAmount(tb.totalDebitsMinorUnits)},${formatAmount(tb.totalCreditsMinorUnits)}`;
    return [header, ...rows, totals].join('\r\n');
  }

  exportTrialBalanceCsv(): void {
    const tb = this.trialBalance();
    if (!tb) {
      return;
    }
    const csv = this.buildTrialBalanceCsv(tb);
    const blob = new Blob([csv], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const anchor = this.document.createElement('a');
    anchor.href = url;
    anchor.download = `trial-balance-${this.asOfDate()}-${tb.currencyCode}.csv`;
    anchor.click();
    URL.revokeObjectURL(url);
  }
}
