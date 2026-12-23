import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LocaleService } from '@orbit-web/shared/i18n';
import { of, throwError } from 'rxjs';
import { AdBannerSlotComponent } from './ad-banner-slot.component';
import { StorefrontAdsApiClient } from './ads.api';
import { PlacementBookingDto } from './ads.models';

function createBooking(
  overrides: Partial<PlacementBookingDto> = {},
): PlacementBookingDto {
  return {
    bookingId: 'b-1',
    slotId: 'slot-1',
    storeId: 'store-1',
    startsAt: '2026-01-01T00:00:00Z',
    endsAt: '2099-01-01T00:00:00Z',
    totalFeeMinorUnits: 100000,
    currencyCode: 'EGP',
    creativeUrl: 'https://cdn.orbit.example/banners/promo-1.webp',
    status: 'Active',
    ...overrides,
  };
}

describe('AdBannerSlotComponent', () => {
  let fixture: ComponentFixture<AdBannerSlotComponent>;
  let apiMock: { getActivePlacements: ReturnType<typeof vi.fn> };
  let localeService: LocaleService;

  beforeEach(async () => {
    apiMock = {
      getActivePlacements: vi.fn().mockReturnValue(of([createBooking()])),
    };

    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [AdBannerSlotComponent],
      providers: [
        LocaleService,
        { provide: StorefrontAdsApiClient, useValue: apiMock },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AdBannerSlotComponent);
    localeService = TestBed.inject(LocaleService);
  });

  it('renders active banners with localized Sponsored badge and accessible region', () => {
    localeService.setLocale('en');
    fixture.componentRef.setInput('slotCode', 'HOMEPAGE_HERO');
    fixture.detectChanges();

    const region: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="ad-banner-slot"]',
    );
    expect(region?.getAttribute('role')).toBe('region');
    expect(region?.getAttribute('aria-label')).toBe('Sponsored banners');

    const img: HTMLImageElement | null = fixture.nativeElement.querySelector(
      'img[data-testid="ad-banner-image"]',
    );
    expect(img?.getAttribute('src')).toBe(
      'https://cdn.orbit.example/banners/promo-1.webp',
    );
    expect(
      fixture.nativeElement.querySelector('[data-testid="sponsored-badge"]')
        ?.textContent,
    ).toContain('Sponsored');
  });

  it('filters out non-active bookings or bookings without creativeUrl', () => {
    apiMock.getActivePlacements.mockReturnValue(
      of([
        createBooking({ bookingId: 'b-active' }),
        createBooking({ bookingId: 'b-paused', status: 'Cancelled' }),
        createBooking({ bookingId: 'b-no-url', creativeUrl: null }),
      ]),
    );

    fixture.componentRef.setInput('slotCode', 'CATEGORY_TOP');
    fixture.detectChanges();

    const items = fixture.nativeElement.querySelectorAll(
      '[data-testid="ad-banner-item"]',
    );
    expect(items).toHaveLength(1);
  });

  it('renders nothing cleanly when no active placements exist or API fails', () => {
    apiMock.getActivePlacements.mockReturnValue(of([]));
    fixture.componentRef.setInput('slotCode', 'HOMEPAGE_HERO');
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="ad-banner-slot"]'),
    ).toBeNull();

    apiMock.getActivePlacements.mockReturnValue(
      throwError(() => new Error('timeout')),
    );
    fixture.componentRef.setInput('slotCode', 'CATEGORY_TOP');
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="ad-banner-slot"]'),
    ).toBeNull();
  });
});
