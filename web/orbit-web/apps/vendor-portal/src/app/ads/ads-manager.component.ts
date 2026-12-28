import { DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  InjectionToken,
  OnInit,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { BrowserNavigationService } from '@orbit-web/shared/auth';
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { catchError, EMPTY, finalize, Subject, switchMap } from 'rxjs';
import { AdsApiClient, createIdempotencyKey } from './ads.api';
import {
  AdPaymentMethod,
  AdsSectionTab,
  AdWalletDto,
  buildMonthCalendarDays,
  calculateCtr,
  calculateRoas,
  CalendarDayCell,
  CampaignPerformanceDto,
  CampaignStatus,
  estimatePlacementFee,
  formatMinorToMajorInput,
  formatMinorUnits,
  formatPercent,
  formatUtcTimestamp,
  isWalletLow,
  MAX_CAMPAIGN_NAME_LENGTH,
  MAX_CREATIVE_URL_LENGTH,
  parseMajorToMinorUnits,
  PAYMENT_METHODS,
  PlacementBookingDto,
  PlacementBookingStatus,
  PlacementSlotDto,
  toIsoDateUtc,
  toUtcDayStartIso,
  toUtcExclusiveEndIso,
  UUID_PATTERN,
  WalletEntryDto,
} from './ads.models';
import { AdsTranslationKey, translateAds } from './ads.translations';

export const ORBIT_WINDOW_NAVIGATOR = new InjectionToken<(url: string) => void>(
  'ORBIT_WINDOW_NAVIGATOR',
  {
    providedIn: 'root',
    factory: () => {
      const navigation = inject(BrowserNavigationService);
      const doc = inject(DOCUMENT);
      return (url: string) => {
        const userAgent = doc.defaultView?.navigator?.userAgent ?? '';
        if (userAgent.toLowerCase().includes('jsdom')) {
          return;
        }
        navigation.navigateExternal(url);
      };
    },
  },
);

function isSafeRedirectUrl(raw: string | null | undefined): raw is string {
  if (!raw) {
    return false;
  }
  try {
    const parsed = new URL(raw.trim());
    return parsed.protocol === 'https:';
  } catch {
    return false;
  }
}

@Component({
  selector: 'orbit-ads-manager',
  standalone: true,
  imports: [],
  templateUrl: './ads-manager.component.html',
  styleUrl: './ads-manager.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[attr.dir]': "isRtl() ? 'rtl' : 'ltr'",
  },
})
export class AdsManagerComponent implements OnInit {
  private readonly api = inject(AdsApiClient);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly windowNavigator = inject(ORBIT_WINDOW_NAVIGATOR);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;
  readonly paymentMethods = PAYMENT_METHODS;

  readonly storeIdInput = signal('');
  readonly activeStoreId = signal<string | null>(null);
  readonly activeTab = signal<AdsSectionTab>('wallet');
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly statusMessage = signal<string | null>(null);
  readonly pendingRedirectUrl = signal<string | null>(null);

  readonly wallet = signal<AdWalletDto | null>(null);
  readonly ledgerEntries = signal<readonly WalletEntryDto[]>([]);
  readonly topUpAmount = signal('');
  readonly topUpMethod = signal<AdPaymentMethod>('card');
  readonly transferAmount = signal('');

  readonly slots = signal<readonly PlacementSlotDto[]>([]);
  readonly selectedSlotId = signal<string>('');
  readonly bookings = signal<readonly PlacementBookingDto[]>([]);
  readonly bookingStart = signal('');
  readonly bookingEnd = signal('');
  readonly creativeUrl = signal('');

  readonly campaigns = signal<readonly CampaignPerformanceDto[]>([]);
  readonly newCampaignName = signal('');
  readonly newCampaignCpc = signal('');
  readonly newCampaignBudget = signal('');
  readonly newCampaignProductId = signal('');
  readonly editingCampaignId = signal<string | null>(null);
  readonly editCpc = signal('');
  readonly editBudget = signal('');

  private readonly nowUtc = new Date();
  private readonly pendingIdempotencyKeys = new Map<
    'topUp' | 'transfer' | 'bookPlacement',
    { fingerprint: string; key: string }
  >();
  private readonly calendarRequests$ = new Subject<{
    storeId: string;
    slotId: string;
    fromIso: string;
    toIso: string;
  }>();
  readonly todayIso = toIsoDateUtc(this.nowUtc);
  readonly calendarYear = signal(this.nowUtc.getUTCFullYear());
  readonly calendarMonth = signal(this.nowUtc.getUTCMonth());

  readonly walletLow = computed(() => isWalletLow(this.wallet()));
  readonly activeCurrency = computed(
    () => this.wallet()?.currencyCode ?? 'EGP',
  );
  readonly exhaustedCampaignCount = computed(
    () => this.campaigns().filter((c) => c.status === 'BudgetExhausted').length,
  );
  readonly selectedSlot = computed(
    () => this.slots().find((s) => s.slotId === this.selectedSlotId()) ?? null,
  );
  readonly calendarMonthLabel = computed(() =>
    new Intl.DateTimeFormat(this.locale() === 'ar-EG' ? 'ar-EG' : 'en-GB', {
      month: 'long',
      year: 'numeric',
      timeZone: 'UTC',
    }).format(new Date(Date.UTC(this.calendarYear(), this.calendarMonth(), 1))),
  );
  readonly calendarDays = computed<CalendarDayCell[]>(() =>
    buildMonthCalendarDays(
      this.calendarYear(),
      this.calendarMonth(),
      this.bookings().filter((b) => b.slotId === this.selectedSlotId()),
      this.bookingStart() || null,
      this.bookingEnd() || null,
      this.todayIso,
    ),
  );
  readonly bookingEstimate = computed(() =>
    estimatePlacementFee(
      this.selectedSlot(),
      this.bookingStart(),
      this.bookingEnd(),
      this.bookings().filter((b) => b.slotId === this.selectedSlotId()),
    ),
  );

  ngOnInit(): void {
    this.calendarRequests$
      .pipe(
        switchMap(({ storeId, slotId, fromIso, toIso }) =>
          this.api.getPlacementCalendar(storeId, slotId, fromIso, toIso).pipe(
            catchError((err: unknown) => {
              this.handleError(err);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((res) => this.bookings.set(res.bookings));

    const resolved =
      this.route.snapshot.paramMap.get('storeId')?.trim() ||
      this.route.snapshot.queryParamMap.get('storeId')?.trim() ||
      '';
    if (resolved) {
      this.storeIdInput.set(resolved);
      if (UUID_PATTERN.test(resolved)) {
        this.loadAll(resolved);
      }
    }
  }

  t(key: AdsTranslationKey): string {
    return translateAds(this.locale(), key);
  }

  money(minorUnits: number, currencyCode?: string): string {
    return formatMinorUnits(
      minorUnits,
      currencyCode ?? this.activeCurrency(),
      this.locale(),
    );
  }

  timestamp(isoUtc: string): string {
    return formatUtcTimestamp(isoUtc, this.locale());
  }

  slotName(slot: PlacementSlotDto): string {
    return this.locale() === 'ar-EG' ? slot.nameAr : slot.nameEn;
  }

  paymentMethodLabel(method: AdPaymentMethod): string {
    const map: Record<AdPaymentMethod, AdsTranslationKey> = {
      card: 'ads.methodCard',
      meeza: 'ads.methodMeeza',
      wallet: 'ads.methodWallet',
      fawry: 'ads.methodFawry',
    };
    return this.t(map[method]);
  }

  bookingStatusLabel(status: PlacementBookingStatus): string {
    const map: Record<PlacementBookingStatus, AdsTranslationKey> = {
      Booked: 'ads.statusBooked',
      Active: 'ads.statusActive',
      Expired: 'ads.statusExpired',
      Cancelled: 'ads.statusCancelled',
    };
    return this.t(map[status]);
  }

  campaignStatusLabel(status: CampaignStatus): string {
    const map: Record<CampaignStatus, AdsTranslationKey> = {
      Draft: 'ads.statusDraft',
      Active: 'ads.statusActive',
      Paused: 'ads.statusPaused',
      BudgetExhausted: 'ads.budgetExhaustedBadge',
      Ended: 'ads.statusEnded',
    };
    return this.t(map[status]);
  }

  ctrDisplay(campaign: CampaignPerformanceDto): string {
    const ctr = calculateCtr(campaign.clicks, campaign.impressions);
    return ctr === null ? '—' : formatPercent(ctr, this.locale());
  }

  roasDisplay(campaign: CampaignPerformanceDto): string {
    const roas = calculateRoas(
      campaign.revenueMinorUnits,
      campaign.spendMinorUnits,
    );
    return roas === null ? '—' : `${roas.toFixed(2)}x`;
  }

  budgetProgressPct(campaign: CampaignPerformanceDto): number {
    if (campaign.dailyBudgetLimitMinorUnits <= 0) {
      return 0;
    }
    return Math.min(
      100,
      Math.round(
        (campaign.dailyBudgetSpentMinorUnits /
          campaign.dailyBudgetLimitMinorUnits) *
          100,
      ),
    );
  }

  selectTab(tab: AdsSectionTab): void {
    this.activeTab.set(tab);
  }

  onStoreIdInput(event: Event): void {
    this.storeIdInput.set((event.target as HTMLInputElement).value);
    this.errorMessage.set(null);
  }

  setValue(event: Event, target: { set(v: string): void }): void {
    target.set((event.target as HTMLInputElement | HTMLSelectElement).value);
  }

  setPaymentMethod(event: Event): void {
    this.topUpMethod.set(
      (event.target as HTMLSelectElement).value as AdPaymentMethod,
    );
  }

  submitLoad(): void {
    const trimmed = this.storeIdInput().trim();
    if (!UUID_PATTERN.test(trimmed)) {
      this.errorMessage.set(this.t('ads.storeIdInvalid'));
      return;
    }
    this.loadAll(trimmed);
  }

  refresh(): void {
    const storeId = this.activeStoreId();
    if (storeId) {
      this.loadAll(storeId);
    }
  }

  submitTopUp(): void {
    const storeId = this.activeStoreId();
    const currency = this.activeCurrency();
    const minor = parseMajorToMinorUnits(this.topUpAmount(), currency);
    if (!storeId || this.busy()) {
      return;
    }
    if (minor === null) {
      this.errorMessage.set(this.t('ads.amountInvalid'));
      return;
    }
    const payload = {
      amountMinorUnits: minor,
      currencyCode: currency,
      paymentMethod: this.topUpMethod(),
    };
    const key = this.resolveIdempotencyKey('topUp', { storeId, ...payload });
    this.clearFeedback();
    this.busy.set(true);
    this.api
      .topUpWallet(storeId, payload, key)
      .pipe(
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.pendingIdempotencyKeys.delete('topUp');
          this.topUpAmount.set('');
          this.statusMessage.set(this.t('ads.topUpSuccess'));
          if (isSafeRedirectUrl(res.redirectUrl)) {
            const safeUrl = res.redirectUrl.trim();
            this.pendingRedirectUrl.set(safeUrl);
            this.windowNavigator(safeUrl);
          }
        },
        error: (err: unknown) => this.handleError(err),
      });
  }

  submitTransfer(): void {
    const storeId = this.activeStoreId();
    const currency = this.activeCurrency();
    const minor = parseMajorToMinorUnits(this.transferAmount(), currency);
    if (!storeId || this.busy()) {
      return;
    }
    if (minor === null) {
      this.errorMessage.set(this.t('ads.amountInvalid'));
      return;
    }
    const payload = {
      amountMinorUnits: minor,
      currencyCode: currency,
    };
    const key = this.resolveIdempotencyKey('transfer', { storeId, ...payload });
    this.clearFeedback();
    this.busy.set(true);
    this.api
      .transferFromSalesBalance(storeId, payload, key)
      .pipe(
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.pendingIdempotencyKeys.delete('transfer');
          const current = this.wallet();
          if (current) {
            this.wallet.set({
              ...current,
              balanceMinorUnits: res.newBalanceMinorUnits,
            });
          }
          this.transferAmount.set('');
          this.statusMessage.set(this.t('ads.transferSuccess'));
        },
        error: (err: unknown) => this.handleError(err),
      });
  }

  onSlotChange(event: Event): void {
    const slotId = (event.target as HTMLSelectElement).value;
    this.selectedSlotId.set(slotId);
    const storeId = this.activeStoreId();
    if (storeId && slotId) {
      this.loadCalendar(storeId, slotId);
    }
  }

  shiftMonth(delta: number): void {
    const moved = new Date(
      Date.UTC(this.calendarYear(), this.calendarMonth() + delta, 1),
    );
    this.calendarYear.set(moved.getUTCFullYear());
    this.calendarMonth.set(moved.getUTCMonth());
    const storeId = this.activeStoreId();
    const slotId = this.selectedSlotId();
    if (storeId && slotId) {
      this.loadCalendar(storeId, slotId);
    }
  }

  pickCalendarDay(day: CalendarDayCell): void {
    if (day.disabled) {
      return;
    }
    const start = this.bookingStart();
    const end = this.bookingEnd();
    if (!start || end || day.isoDate < start) {
      this.bookingStart.set(day.isoDate);
      this.bookingEnd.set('');
      return;
    }
    this.bookingEnd.set(day.isoDate);
  }

  estimateErrorText(): string | null {
    const reason = this.bookingEstimate()?.reason;
    if (!reason) {
      return null;
    }
    const map = {
      invalidRange: 'ads.bookingInvalidRange',
      belowMin: 'ads.bookingBelowMin',
      aboveMax: 'ads.bookingAboveMax',
      overlap: 'ads.bookingOverlap',
    } as const;
    return this.t(map[reason]);
  }

  submitBooking(): void {
    const storeId = this.activeStoreId();
    const slotId = this.selectedSlotId();
    const estimate = this.bookingEstimate();
    if (!storeId || !slotId || this.busy()) {
      return;
    }
    if (!estimate || !estimate.valid) {
      this.errorMessage.set(
        this.estimateErrorText() ?? this.t('ads.bookingInvalidRange'),
      );
      return;
    }
    const creative = this.creativeUrl().trim();
    if (creative.length > MAX_CREATIVE_URL_LENGTH) {
      this.errorMessage.set(this.t('ads.creativeUrlInvalid'));
      return;
    }
    const payload = {
      slotId,
      startsAt: toUtcDayStartIso(this.bookingStart()),
      endsAt: toUtcExclusiveEndIso(this.bookingEnd()),
      creativeUrl: creative || null,
    };
    const key = this.resolveIdempotencyKey('bookPlacement', {
      storeId,
      ...payload,
    });
    this.clearFeedback();
    this.busy.set(true);
    this.api
      .bookPlacement(storeId, payload, key)
      .pipe(
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.pendingIdempotencyKeys.delete('bookPlacement');
          this.bookings.update((items) => [
            {
              bookingId: res.bookingId,
              slotId: res.slotId,
              storeId: res.storeId,
              startsAt: res.startsAt,
              endsAt: res.endsAt,
              totalFeeMinorUnits: res.totalFeeMinorUnits,
              currencyCode: res.currencyCode,
              creativeUrl: creative || null,
              status: 'Booked',
            },
            ...items,
          ]);
          const current = this.wallet();
          if (current) {
            this.wallet.set({
              ...current,
              balanceMinorUnits: res.walletBalanceAfterMinorUnits,
            });
          }
          this.bookingStart.set('');
          this.bookingEnd.set('');
          this.creativeUrl.set('');
          this.statusMessage.set(this.t('ads.bookingSuccess'));
        },
        error: (err: unknown) => this.handleError(err),
      });
  }

  cancelBooking(bookingId: string): void {
    const storeId = this.activeStoreId();
    if (!storeId || this.busy()) {
      return;
    }
    this.clearFeedback();
    this.busy.set(true);
    this.api
      .cancelBooking(storeId, bookingId, { reason: null })
      .pipe(
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.bookings.update((items) =>
            items.map((item) =>
              item.bookingId === res.bookingId
                ? { ...item, status: 'Cancelled' }
                : item,
            ),
          );
          const current = this.wallet();
          if (current) {
            this.wallet.set({
              ...current,
              balanceMinorUnits:
                current.balanceMinorUnits + res.refundMinorUnits,
            });
          }
          this.statusMessage.set(this.t('ads.cancelSuccess'));
        },
        error: (err: unknown) => this.handleError(err),
      });
  }

  submitCreateCampaign(): void {
    const storeId = this.activeStoreId();
    const currency = this.activeCurrency();
    if (!storeId || this.busy()) {
      return;
    }
    const name = this.newCampaignName().trim();
    if (!name || name.length > MAX_CAMPAIGN_NAME_LENGTH) {
      this.errorMessage.set(this.t('ads.campaignNameInvalid'));
      return;
    }
    const maxCpc = parseMajorToMinorUnits(this.newCampaignCpc(), currency);
    const dailyBudget = parseMajorToMinorUnits(
      this.newCampaignBudget(),
      currency,
    );
    if (maxCpc === null || dailyBudget === null) {
      this.errorMessage.set(this.t('ads.amountInvalid'));
      return;
    }
    const targetProductId = this.newCampaignProductId().trim();
    if (targetProductId && !UUID_PATTERN.test(targetProductId)) {
      this.errorMessage.set(this.t('ads.storeIdInvalid'));
      return;
    }
    this.clearFeedback();
    this.busy.set(true);
    this.api
      .createCampaign(storeId, {
        name,
        maxCpcMinorUnits: maxCpc,
        dailyBudgetLimitMinorUnits: dailyBudget,
        currencyCode: currency,
        targetProductId: targetProductId || null,
        scheduleStartsAt: null,
        scheduleEndsAt: null,
      })
      .pipe(
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (created) => {
          this.campaigns.update((list) => [created, ...list]);
          this.newCampaignName.set('');
          this.newCampaignCpc.set('');
          this.newCampaignBudget.set('');
          this.newCampaignProductId.set('');
          this.statusMessage.set(this.t('ads.campaignCreated'));
        },
        error: (err: unknown) => this.handleError(err),
      });
  }

  startEditControls(campaign: CampaignPerformanceDto): void {
    this.editingCampaignId.set(campaign.campaignId);
    this.editCpc.set(
      formatMinorToMajorInput(campaign.maxCpcMinorUnits, campaign.currencyCode),
    );
    this.editBudget.set(
      formatMinorToMajorInput(
        campaign.dailyBudgetLimitMinorUnits,
        campaign.currencyCode,
      ),
    );
  }

  saveControls(campaign: CampaignPerformanceDto): void {
    const storeId = this.activeStoreId();
    if (!storeId || this.busy()) {
      return;
    }
    const maxCpc = parseMajorToMinorUnits(
      this.editCpc(),
      campaign.currencyCode,
    );
    const dailyBudget = parseMajorToMinorUnits(
      this.editBudget(),
      campaign.currencyCode,
    );
    if (maxCpc === null || dailyBudget === null) {
      this.errorMessage.set(this.t('ads.amountInvalid'));
      return;
    }
    this.clearFeedback();
    this.busy.set(true);
    this.api
      .updateCampaignControls(storeId, campaign.campaignId, {
        maxCpcMinorUnits: maxCpc,
        dailyBudgetLimitMinorUnits: dailyBudget,
      })
      .pipe(
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (updated) => {
          this.campaigns.update((list) =>
            list.map((c) =>
              c.campaignId === updated.campaignId ? updated : c,
            ),
          );
          this.editingCampaignId.set(null);
          this.statusMessage.set(this.t('ads.controlsUpdated'));
        },
        error: (err: unknown) => this.handleError(err),
      });
  }

  toggleCampaignStatus(campaign: CampaignPerformanceDto): void {
    const storeId = this.activeStoreId();
    if (!storeId || this.busy()) {
      return;
    }
    const target: 'Active' | 'Paused' =
      campaign.status === 'Active' ? 'Paused' : 'Active';
    this.clearFeedback();
    this.busy.set(true);
    this.api
      .updateCampaignStatus(storeId, campaign.campaignId, { status: target })
      .pipe(
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (updated) => {
          this.campaigns.update((list) =>
            list.map((c) =>
              c.campaignId === updated.campaignId ? updated : c,
            ),
          );
          this.statusMessage.set(this.t('ads.statusUpdated'));
        },
        error: (err: unknown) => this.handleError(err),
      });
  }

  private loadAll(storeId: string): void {
    this.activeStoreId.set(storeId);
    this.loading.set(true);
    this.clearFeedback();

    this.api
      .getWallet(storeId)
      .pipe(
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.wallet.set(res.wallet);
          this.ledgerEntries.set(res.entries);
        },
        error: (err: unknown) => this.handleError(err),
      });

    this.api
      .getPlacementSlots()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (slots) => {
          const active = slots.filter((s) => s.isActive);
          this.slots.set(active);
          if (active.length > 0) {
            const slotId = this.selectedSlotId() || active[0].slotId;
            this.selectedSlotId.set(slotId);
            this.loadCalendar(storeId, slotId);
          }
        },
        error: (err: unknown) => this.handleError(err),
      });

    this.api
      .getCampaigns(storeId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) => this.campaigns.set(list),
        error: (err: unknown) => this.handleError(err),
      });
  }

  private loadCalendar(storeId: string, slotId: string): void {
    const fromIso = new Date(
      Date.UTC(this.calendarYear(), this.calendarMonth(), 1),
    )
      .toISOString()
      .replace('.000Z', 'Z');
    const toIso = new Date(
      Date.UTC(this.calendarYear(), this.calendarMonth() + 1, 1),
    )
      .toISOString()
      .replace('.000Z', 'Z');
    this.calendarRequests$.next({ storeId, slotId, fromIso, toIso });
  }

  private resolveIdempotencyKey(
    command: 'topUp' | 'transfer' | 'bookPlacement',
    payload: unknown,
  ): string {
    const fingerprint = JSON.stringify(payload);
    const existing = this.pendingIdempotencyKeys.get(command);
    if (existing && existing.fingerprint === fingerprint) {
      return existing.key;
    }
    const key = createIdempotencyKey();
    this.pendingIdempotencyKeys.set(command, { fingerprint, key });
    return key;
  }

  private clearFeedback(): void {
    this.errorMessage.set(null);
    this.statusMessage.set(null);
    this.pendingRedirectUrl.set(null);
  }

  private handleError(err: unknown): void {
    const problem = extractProblemDetails(err);
    this.errorMessage.set(
      problem?.detail ?? problem?.title ?? this.t('ads.errorFallback'),
    );
  }
}
