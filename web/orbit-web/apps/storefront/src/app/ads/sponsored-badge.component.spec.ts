import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LocaleService } from '@orbit-web/shared/i18n';
import { SponsoredSlotDto } from './ads.models';
import { SponsoredBadgeComponent } from './sponsored-badge.component';

const MOCK_SLOT: SponsoredSlotDto = {
  campaignId: 'c-1',
  storeId: 'st-1',
  productId: 'p-1',
  slotPosition: 1,
  clickToken: 'sample-click',
  tokenExpiresAt: '2099-12-31T23:59:59Z',
};

describe('SponsoredBadgeComponent', () => {
  let fixture: ComponentFixture<SponsoredBadgeComponent>;
  let localeService: LocaleService;

  beforeEach(async () => {
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [SponsoredBadgeComponent],
      providers: [LocaleService],
    }).compileComponents();

    fixture = TestBed.createComponent(SponsoredBadgeComponent);
    localeService = TestBed.inject(LocaleService);
  });

  it('renders Sponsored label with accessible aria-label in English', () => {
    localeService.setLocale('en');
    fixture.componentRef.setInput('slot', MOCK_SLOT);
    fixture.detectChanges();

    const badge: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="sponsored-badge"]',
    );
    expect(badge?.textContent?.trim()).toBe('Sponsored');
    expect(badge?.getAttribute('role')).toBe('note');
    expect(badge?.getAttribute('aria-label')).toContain('Sponsored');
  });

  it('renders Arabic Sponsored label (إعلان ممول) in ar-EG locale', () => {
    localeService.setLocale('ar-EG');
    fixture.componentRef.setInput('slot', MOCK_SLOT);
    fixture.detectChanges();

    const badge: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="sponsored-badge"]',
    );
    expect(badge?.textContent?.trim()).toBe('إعلان ممول');
    expect(badge?.getAttribute('aria-label')).toContain('مُموَّل');
  });

  it('hides when isSponsored is false', () => {
    fixture.componentRef.setInput('isSponsored', false);
    fixture.componentRef.setInput('slot', MOCK_SLOT);
    fixture.detectChanges();

    const badge: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="sponsored-badge"]',
    );
    expect(badge).toBeNull();
  });

  it('renders when isSponsored is true even without a slot DTO', () => {
    localeService.setLocale('en');
    fixture.componentRef.setInput('isSponsored', true);
    fixture.componentRef.setInput('slot', null);
    fixture.detectChanges();

    const badge: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="sponsored-badge"]',
    );
    expect(badge?.textContent?.trim()).toBe('Sponsored');
  });
});
