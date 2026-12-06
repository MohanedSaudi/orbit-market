import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import { ReconciliationRunDto, TrialBalanceDto } from './finance.models';

@Injectable({ providedIn: 'root' })
export class FinanceApiClient {
  private readonly bff = inject(BffHttpClient);

  getTrialBalance(
    asOfUtc?: string,
    currency = 'EGP',
  ): Observable<TrialBalanceDto> {
    let params = new HttpParams();
    if (asOfUtc && asOfUtc.trim().length > 0) {
      params = params.set('asOf', asOfUtc.trim());
    }
    if (currency.trim().length > 0) {
      params = params.set('currency', currency.trim());
    }
    return this.bff.get<TrialBalanceDto>(
      '/api/v1/payments/ledger/trial-balance',
      params,
    );
  }

  getReconciliationReport(
    reportDate?: string,
    currency = 'EGP',
    provider?: string,
  ): Observable<ReconciliationRunDto> {
    let params = new HttpParams();
    if (reportDate && reportDate.trim().length > 0) {
      params = params.set('reportDate', reportDate.trim());
    }
    if (currency.trim().length > 0) {
      params = params.set('currency', currency.trim());
    }
    if (provider && provider.trim().length > 0) {
      params = params.set('provider', provider.trim());
    }
    return this.bff.get<ReconciliationRunDto>(
      '/api/v1/payments/reconciliation',
      params,
    );
  }
}
