import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { BrowserNavigationService } from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import { AccountLoginPageComponent } from './account-login-page.component';

describe('AccountLoginPageComponentSpec', () => {
  let navigatedUrls: string[];
  let localeService: LocaleService;

  beforeEach(async () => {
    navigatedUrls = [];

    const mockNavigation: Pick<
      BrowserNavigationService,
      'navigateExternal' | 'getCurrentRelativeUrl'
    > = {
      navigateExternal: (url: string) => {
        navigatedUrls.push(url);
      },
      getCurrentRelativeUrl: () => '/account/login',
    };

    await TestBed.configureTestingModule({
      imports: [AccountLoginPageComponent],
      providers: [
        { provide: BrowserNavigationService, useValue: mockNavigation },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              queryParamMap: convertToParamMap({
                returnUrl: '/account/sessions',
              }),
            },
          },
        },
      ],
    }).compileComponents();

    localeService = TestBed.inject(LocaleService);
  });

  it('redirects to /bff/login with returnUrl and switches cleanly between ar-EG and en', async () => {
    const fixture = TestBed.createComponent(AccountLoginPageComponent);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('تسجيل الدخول أو إنشاء حساب');
    expect(el.textContent).not.toContain('Sign in or create');

    el.querySelector<HTMLButtonElement>(
      '[data-testid="bff-login-button"]',
    )?.click();
    expect(navigatedUrls).toEqual([
      '/bff/login?returnUrl=%2Faccount%2Fsessions',
    ]);

    localeService.setLocale('en');
    await fixture.whenStable();

    expect(el.textContent).toContain('Sign in or create an account');
  });
});
