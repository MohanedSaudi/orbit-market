import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PromotionDto } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { ListingPromoBadgeComponent } from './listing-promo-badge.component';

function createPromotion(overrides: Partial<PromotionDto> = {}): PromotionDto {
  return {
    promotionId: 'promo-1',
    storeId: 'store-1',
    campaignId: null,
    name: 'Spring Sale',
    stage: 'Item',
    stackingGroup: 'Stackable',
    priority: 1,
    startsAt: '2026-01-01T00:00:00Z',
    endsAt: '2099-12-31T23:59:59Z',
    totalBudgetMinorUnits: null,
    spentBudgetMinorUnits: 0,
    budgetCurrencyCode: 'EGP',
    allowsCouponStacking: true,
    isActive: true,
    expiredAt: null,
    rule: {
      discountKind: 'Percentage',
      percentage: 20,
      amountMinorUnits: null,
      maxDiscountMinorUnits: null,
      minimumBasketMinorUnits: null,
      buyQuantity: null,
      getQuantity: null,
      currencyCode: 'EGP',
      funding: 'Vendor',
      targetSkuIds: [],
    },
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
    ...overrides,
  };
}

describe('ListingPromoBadgeComponent', () => {
  let fixture: ComponentFixture<ListingPromoBadgeComponent>;
  let localeService: LocaleService;

  beforeEach(async () => {
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ListingPromoBadgeComponent],
      providers: [LocaleService],
    }).compileComponents();

    fixture = TestBed.createComponent(ListingPromoBadgeComponent);
    localeService = TestBed.inject(LocaleService);
  });

  it('renders localized percentage badge in English for active promotion', () => {
    localeService.setLocale('en');
    fixture.componentRef.setInput('promotion', createPromotion());
    fixture.detectChanges();

    const badge: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="listing-promo-badge"]',
    );
    expect(badge?.textContent).toContain('20% OFF');
  });

  it('renders localized percentage badge in Arabic (ar-EG)', () => {
    localeService.setLocale('ar-EG');
    fixture.componentRef.setInput('promotion', createPromotion());
    fixture.detectChanges();

    const badge: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="listing-promo-badge"]',
    );
    expect(badge?.textContent).toContain('خصم 20%');
  });

  it('hides badge when promotion is inactive or expired', () => {
    fixture.componentRef.setInput(
      'promotion',
      createPromotion({ isActive: false }),
    );
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector(
        '[data-testid="listing-promo-badge"]',
      ),
    ).toBeNull();

    fixture.componentRef.setInput(
      'promotion',
      createPromotion({
        isActive: true,
        expiredAt: '2026-02-01T00:00:00Z',
      }),
    );
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector(
        '[data-testid="listing-promo-badge"]',
      ),
    ).toBeNull();
  });
});
