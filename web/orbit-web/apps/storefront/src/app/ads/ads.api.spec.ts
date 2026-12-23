import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { StorefrontAdsApiClient } from './ads.api';
import { PlacementBookingDto, SponsoredSlotDto } from './ads.models';

describe('StorefrontAdsApiClient', () => {
  let api: StorefrontAdsApiClient;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        StorefrontAdsApiClient,
      ],
    });
    api = TestBed.inject(StorefrontAdsApiClient);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('posts signed click token to api/v1/ads/clicks', () => {
    let accepted = false;
    api.recordClick('sample-click').subscribe((res) => {
      accepted = res.accepted;
    });

    const req = httpMock.expectOne('/bff/api/v1/ads/clicks');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ clickToken: 'sample-click' });
    req.flush({ accepted: true, charged: true });

    expect(accepted).toBe(true);
  });

  it('fetches active placements with slotCode query param', () => {
    const mockBookings: PlacementBookingDto[] = [
      {
        bookingId: 'b-1',
        slotId: 's-1',
        storeId: 'st-1',
        startsAt: '2026-01-01T00:00:00Z',
        endsAt: '2099-01-01T00:00:00Z',
        totalFeeMinorUnits: 50000,
        currencyCode: 'EGP',
        creativeUrl: 'https://cdn.orbit.example/banners/hero-1.webp',
        status: 'Active',
      },
    ];
    let result: readonly PlacementBookingDto[] = [];

    api.getActivePlacements('HOMEPAGE_HERO').subscribe((res) => {
      result = res;
    });

    const req = httpMock.expectOne(
      (r) =>
        r.url === '/bff/api/v1/ads/placements' &&
        r.params.get('slotCode') === 'HOMEPAGE_HERO',
    );
    expect(req.request.method).toBe('GET');
    req.flush(mockBookings);

    expect(result).toHaveLength(1);
    expect(result[0].bookingId).toBe('b-1');
  });

  it('fetches sponsored slots with optional query, categoryId, and maxSlots', () => {
    const mockSlots: SponsoredSlotDto[] = [
      {
        campaignId: 'c-1',
        storeId: 'st-1',
        productId: 'p-1',
        slotPosition: 1,
        clickToken: 'tok-abc',
        tokenExpiresAt: '2099-01-01T00:00:00Z',
      },
    ];
    let result: readonly SponsoredSlotDto[] = [];

    api
      .getSponsoredSlots({ q: 'phone', categoryId: 'cat-1', maxSlots: 3 })
      .subscribe((res) => {
        result = res;
      });

    const req = httpMock.expectOne(
      (r) =>
        r.url === '/bff/api/v1/ads/sponsored-slots' &&
        r.params.get('q') === 'phone' &&
        r.params.get('categoryId') === 'cat-1' &&
        r.params.get('maxSlots') === '3',
    );
    expect(req.request.method).toBe('GET');
    req.flush(mockSlots);

    expect(result).toHaveLength(1);
    expect(result[0].clickToken).toBe('tok-abc');
  });
});
