import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import {
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { LocaleService, provideOrbitLocale } from '@orbit-web/shared/i18n';
import { AdminFinanceDashboardComponent } from './admin-finance-dashboard.component';
import { ReconciliationRunDto, TrialBalanceDto } from './finance.models';
import { FINANCE_ROUTES } from './finance.routes';

const TRIAL_BALANCE_SAMPLE: TrialBalanceDto = {
  asOfUtc: '2026-12-05T23:59:59Z',
  currencyCode: 'EGP',
  totalDebitsMinorUnits: 150000,
  totalCreditsMinorUnits: 150000,
  lines: [
    {
      ledgerAccountId: 'acc-1',
      accountCode: '1010',
      accountName: 'Platform Cash',
      accountType: 'Asset',
      totalDebitsMinorUnits: 150000,
      totalCreditsMinorUnits: 0,
    },
    {
      ledgerAccountId: 'acc-2',
      accountCode: '2010',
      accountName: 'Vendor Escrow',
      accountType: 'Liability',
      totalDebitsMinorUnits: 0,
      totalCreditsMinorUnits: 150000,
    },
  ],
};

const RECONCILIATION_WITH_DISCREPANCY: ReconciliationRunDto = {
  reconciliationRunId: 'run-1',
  reportDate: '2026-12-05',
  providerName: 'Paymob',
  currencyCode: 'EGP',
  status: 'DiscrepancyFound',
  ledgerItemCount: 12,
  providerItemCount: 12,
  ledgerNetMinorUnits: 150000,
  providerNetMinorUnits: 149500,
  executedAt: '2026-12-06T02:00:00Z',
  discrepancies: [
    {
      discrepancyId: 'disc-1',
      type: 'AmountMismatch',
      providerTransactionId: 'pmob-tx-991',
      paymentIntentId: 'pi-123',
      operationType: 'Capture',
      expectedLedgerMinorUnits: 50000,
      providerReportedMinorUnits: 49500,
      differenceMinorUnits: 500,
      currencyCode: 'EGP',
      description: 'Provider reported 5.00 EGP less than ledger capture.',
    },
  ],
};

describe('AdminFinanceDashboardComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminFinanceDashboardComponent],
      providers: [
        provideRouter([]),
        provideOrbitLocale('en'),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth({}),
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('loads as-of trial balance when date is selected, renders balanced table, and exports CSV', () => {
    const fixture = TestBed.createComponent(AdminFinanceDashboardComponent);
    const component = fixture.componentInstance;
    component.asOfDate.set('2026-12-05');
    component.reportDate.set('2026-12-05');
    fixture.detectChanges();

    const tbReq = httpTesting.expectOne(
      '/bff/api/v1/payments/ledger/trial-balance?asOf=2026-12-05T23:59:59Z&currency=EGP',
    );
    tbReq.flush(TRIAL_BALANCE_SAMPLE);

    const recReq = httpTesting.expectOne(
      '/bff/api/v1/payments/reconciliation?reportDate=2026-12-05&currency=EGP',
    );
    recReq.flush(RECONCILIATION_WITH_DISCREPANCY);

    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Balanced (Debits = Credits)');
    expect(el.textContent).toContain('1010');
    expect(el.textContent).toContain('Platform Cash');
    expect(el.textContent).toContain('1,500.00');

    const csv = component.buildTrialBalanceCsv(TRIAL_BALANCE_SAMPLE);
    expect(csv).toContain(
      'Account Code,Account Name,Account Type,Debits,Credits',
    );
    expect(csv).toContain('1010,Platform Cash,Asset,1500.00,0.00');
    expect(csv).toContain('Totals,,,1500.00,1500.00');
  });

  it('renders reconciliation discrepancy mismatch details and handles ProblemDetails errors', () => {
    const fixture = TestBed.createComponent(AdminFinanceDashboardComponent);
    const component = fixture.componentInstance;
    component.asOfDate.set('2026-12-05');
    component.reportDate.set('2026-12-05');
    fixture.detectChanges();

    httpTesting
      .expectOne(
        '/bff/api/v1/payments/ledger/trial-balance?asOf=2026-12-05T23:59:59Z&currency=EGP',
      )
      .flush(TRIAL_BALANCE_SAMPLE);

    httpTesting
      .expectOne(
        '/bff/api/v1/payments/reconciliation?reportDate=2026-12-05&currency=EGP',
      )
      .flush(RECONCILIATION_WITH_DISCREPANCY);

    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('DiscrepancyFound');
    expect(el.textContent).toContain('AmountMismatch');
    expect(el.textContent).toContain('pmob-tx-991');
    expect(el.textContent).toContain(
      'Provider reported 5.00 EGP less than ledger capture.',
    );

    component.reportDate.set('2026-12-01');
    component.loadReconciliation();

    const errReq = httpTesting.expectOne(
      '/bff/api/v1/payments/reconciliation?reportDate=2026-12-01&currency=EGP',
    );
    errReq.flush(
      { detail: 'Reconciliation run not found for date.' },
      { status: 404, statusText: 'Not Found' },
    );

    fixture.detectChanges();
    expect(el.textContent).toContain('Reconciliation run not found for date.');
  });

  it('supports Arabic RTL rendering and defines Finance/Admin role guard on route', () => {
    localeService.setLocale('ar-EG');
    const fixture = TestBed.createComponent(AdminFinanceDashboardComponent);
    const component = fixture.componentInstance;
    component.asOfDate.set('2026-12-05');
    component.reportDate.set('2026-12-05');
    fixture.detectChanges();

    httpTesting
      .expectOne(
        '/bff/api/v1/payments/ledger/trial-balance?asOf=2026-12-05T23:59:59Z&currency=EGP',
      )
      .flush(TRIAL_BALANCE_SAMPLE);
    httpTesting
      .expectOne(
        '/bff/api/v1/payments/reconciliation?reportDate=2026-12-05&currency=EGP',
      )
      .flush(RECONCILIATION_WITH_DISCREPANCY);

    fixture.detectChanges();

    const section = fixture.nativeElement.querySelector(
      'section',
    ) as HTMLElement;
    expect(section.getAttribute('dir')).toBe('rtl');
    expect(section.textContent).toContain('الرقابة المالية ودفتر الأستاذ');
    expect(FINANCE_ROUTES[0].canActivate?.length).toBe(1);
  });

  it('formats 3-decimal (KWD/BHD/JOD/OMR/TND) and 0-decimal (JPY/KRW) currencies accurately in UI and CSV', () => {
    const fixture = TestBed.createComponent(AdminFinanceDashboardComponent);
    const component = fixture.componentInstance;
    component.asOfDate.set('2026-12-05');
    component.reportDate.set('2026-12-05');
    component.trialBalanceCurrency.set('KWD');
    component.reconciliationCurrency.set('KWD');
    fixture.detectChanges();

    const kwdTrialBalance: TrialBalanceDto = {
      asOfUtc: '2026-12-05T23:59:59Z',
      currencyCode: 'KWD',
      totalDebitsMinorUnits: 1255,
      totalCreditsMinorUnits: 1255,
      lines: [
        {
          ledgerAccountId: 'acc-kwd-1',
          accountCode: '1010',
          accountName: 'Kuwait Cash',
          accountType: 'Asset',
          totalDebitsMinorUnits: 1255,
          totalCreditsMinorUnits: 0,
        },
      ],
    };

    httpTesting
      .expectOne(
        '/bff/api/v1/payments/ledger/trial-balance?asOf=2026-12-05T23:59:59Z&currency=KWD',
      )
      .flush(kwdTrialBalance);
    httpTesting
      .expectOne(
        '/bff/api/v1/payments/reconciliation?reportDate=2026-12-05&currency=KWD',
      )
      .flush({
        ...RECONCILIATION_WITH_DISCREPANCY,
        currencyCode: 'KWD',
        ledgerNetMinorUnits: 1255,
        providerNetMinorUnits: 1250,
        discrepancies: [
          {
            ...RECONCILIATION_WITH_DISCREPANCY.discrepancies[0],
            currencyCode: 'KWD',
            expectedLedgerMinorUnits: 1255,
            providerReportedMinorUnits: 1250,
            differenceMinorUnits: 5,
          },
        ],
      });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('1.255');
    expect(el.textContent).toContain('0.005');

    const kwdCsv = component.buildTrialBalanceCsv(kwdTrialBalance);
    expect(kwdCsv).toContain('1010,Kuwait Cash,Asset,1.255,0.000');
    expect(kwdCsv).toContain('Totals,,,1.255,1.255');

    expect(component.formatMinorUnits(500, 'JPY')).toBe('500');
    const jpyCsv = component.buildTrialBalanceCsv({
      ...kwdTrialBalance,
      currencyCode: 'JPY',
      totalDebitsMinorUnits: 500,
      totalCreditsMinorUnits: 500,
      lines: [
        {
          ...kwdTrialBalance.lines[0],
          totalDebitsMinorUnits: 500,
          totalCreditsMinorUnits: 0,
        },
      ],
    });
    expect(jpyCsv).toContain('1010,Kuwait Cash,Asset,500,0');
  });
});
