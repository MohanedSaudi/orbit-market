export interface TrialBalanceLineDto {
  readonly ledgerAccountId: string;
  readonly accountCode: string;
  readonly accountName: string;
  readonly accountType: string;
  readonly totalDebitsMinorUnits: number;
  readonly totalCreditsMinorUnits: number;
}

export interface TrialBalanceDto {
  readonly asOfUtc: string;
  readonly currencyCode: string;
  readonly totalDebitsMinorUnits: number;
  readonly totalCreditsMinorUnits: number;
  readonly lines: readonly TrialBalanceLineDto[];
}

export interface ReconciliationDiscrepancyDto {
  readonly discrepancyId: string;
  readonly type: string;
  readonly providerTransactionId: string;
  readonly paymentIntentId: string | null;
  readonly operationType: string;
  readonly expectedLedgerMinorUnits: number;
  readonly providerReportedMinorUnits: number;
  readonly differenceMinorUnits: number;
  readonly currencyCode: string;
  readonly description: string;
}

export interface ReconciliationRunDto {
  readonly reconciliationRunId: string;
  readonly reportDate: string;
  readonly providerName: string;
  readonly currencyCode: string;
  readonly status: string;
  readonly ledgerItemCount: number;
  readonly providerItemCount: number;
  readonly ledgerNetMinorUnits: number;
  readonly providerNetMinorUnits: number;
  readonly executedAt: string;
  readonly discrepancies: readonly ReconciliationDiscrepancyDto[];
}
