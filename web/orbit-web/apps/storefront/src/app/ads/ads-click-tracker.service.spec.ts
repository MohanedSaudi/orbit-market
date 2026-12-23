import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { StorefrontAdsApiClient } from './ads.api';
import { AdsClickTrackerService } from './ads-click-tracker.service';

describe('AdsClickTrackerService', () => {
  let service: AdsClickTrackerService;
  let apiMock: { recordClick: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    apiMock = {
      recordClick: vi.fn().mockReturnValue(of({ accepted: true })),
    };

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        AdsClickTrackerService,
        { provide: StorefrontAdsApiClient, useValue: apiMock },
      ],
    });
    service = TestBed.inject(AdsClickTrackerService);
  });

  it('posts a valid non-expired click token through BFF api client', () => {
    service.trackClick('tok-valid-1', '2099-01-01T00:00:00Z');

    expect(apiMock.recordClick).toHaveBeenCalledTimes(1);
    expect(apiMock.recordClick).toHaveBeenCalledWith('tok-valid-1');
    expect(service.trackedCount()).toBe(1);
  });

  it('deduplicates repeat clicks for the same token within session', () => {
    service.trackClick('tok-dup-1', '2099-01-01T00:00:00Z');
    service.trackClick('tok-dup-1', '2099-01-01T00:00:00Z');

    expect(apiMock.recordClick).toHaveBeenCalledTimes(1);
    expect(service.trackedCount()).toBe(1);
  });

  it('ignores blank or expired click tokens', () => {
    service.trackClick('   ', '2099-01-01T00:00:00Z');
    service.trackClick('tok-expired', '2020-01-01T00:00:00Z');

    expect(apiMock.recordClick).not.toHaveBeenCalled();
    expect(service.trackedCount()).toBe(0);
  });

  it('swallows API errors without breaking navigation and records lastError', () => {
    apiMock.recordClick.mockReturnValue(
      throwError(() => new Error('Network down')),
    );

    expect(() =>
      service.trackClick('tok-fail-1', '2099-01-01T00:00:00Z'),
    ).not.toThrow();
    expect(service.lastError()).toBe('click_tracking_failed');
  });
});
