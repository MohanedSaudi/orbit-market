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
import { UserProfileDto } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { AccountProfilePageComponent } from './account-profile-page.component';

const UNVERIFIED_PROFILE: UserProfileDto = {
  userId: 'user-1',
  keycloakSubjectId: 'sub-1',
  email: 'buyer@orbit.test',
  phoneNumber: null,
  displayName: 'Nadia Hassan',
  emailVerified: false,
  emailVerifiedAt: null,
  status: 'Active',
  createdAt: '2026-11-01T10:00:00Z',
};

describe('AccountProfilePageComponentSpec', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AccountProfilePageComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth({
          mfaEnrollmentUrl:
            'https://id.orbit.test/realms/orbit/account/#/security/signingin',
        }),
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('displays unverified email warning, Keycloak MFA link, and switches accurately between ar-EG and en', async () => {
    const fixture = TestBed.createComponent(AccountProfilePageComponent);
    fixture.detectChanges();

    const req = httpTesting.expectOne('/bff/api/identity/profiles/me');
    expect(req.request.method).toBe('GET');
    expect(req.request.headers.get('X-CSRF')).toBe('1');
    req.flush(UNVERIFIED_PROFILE);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('الملف الشخصي والأمان');
    expect(el.textContent).toContain('غير مؤكد');
    expect(el.textContent).toContain('إتمام الطلبات متوقف');
    expect(el.textContent).not.toContain('Account Profile');

    const mfaLink = el.querySelector<HTMLAnchorElement>(
      '[data-testid="mfa-setup-link"]',
    );
    expect(mfaLink?.href).toBe(
      'https://id.orbit.test/realms/orbit/account/#/security/signingin',
    );

    localeService.setLocale('en');
    await fixture.whenStable();

    expect(el.textContent).toContain('Account Profile & Security');
    expect(el.textContent).toContain('Not Verified');
    expect(el.textContent).toContain('Checkout stays blocked');
  });
});
