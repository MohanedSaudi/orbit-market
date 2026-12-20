import { DOCUMENT } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideOrbitLocale } from '@orbit-web/shared/i18n';
import { App } from './app';

describe('Admin Portal App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideOrbitLocale('en'),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    }).compileComponents();
  });

  it('renders admin portal shell in en LTR and toggles cleanly to ar-EG RTL', async () => {
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    http.expectOne('/bff/user').flush({
      sub: 'admin-1',
      email: 'admin@orbit.market',
      name: 'Admin',
      isImpersonating: false,
      actorId: null,
      subjectId: null,
      impersonationId: null,
      impersonationExpiresAt: null,
    });
    await fixture.whenStable();

    const doc = TestBed.inject(DOCUMENT);
    const compiled = fixture.nativeElement as HTMLElement;

    expect(doc.documentElement.lang).toBe('en');
    expect(doc.documentElement.dir).toBe('ltr');
    expect(compiled.querySelector('h1')?.textContent).toContain('Admin Portal');

    compiled
      .querySelector<HTMLButtonElement>('[data-testid="locale-toggle"]')
      ?.click();
    await fixture.whenStable();

    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(compiled.querySelector('h1')?.textContent).toContain('لوحة الإدارة');
    http.verify();
  });
});
