import { DOCUMENT } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { LocaleService, provideOrbitLocale } from './locale.service';
import { TRANSLATIONS } from './translations';

describe('LocaleService', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({});
  });

  it('defaults to ar-EG with rtl direction and updates document attributes', () => {
    const service = TestBed.inject(LocaleService);
    const doc = TestBed.inject(DOCUMENT);

    expect(service.locale()).toBe('ar-EG');
    expect(service.direction()).toBe('rtl');
    expect(service.isRtl()).toBe(true);
    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
  });

  it('toggles between ar-EG (rtl) and en (ltr) and updates document dir and lang', () => {
    const service = TestBed.inject(LocaleService);
    const doc = TestBed.inject(DOCUMENT);

    service.toggleLocale();
    expect(service.locale()).toBe('en');
    expect(service.direction()).toBe('ltr');
    expect(service.isRtl()).toBe(false);
    expect(doc.documentElement.lang).toBe('en');
    expect(doc.documentElement.dir).toBe('ltr');
    expect(service.translate('app.brand')).toBe('Orbit Market');

    service.toggleLocale();
    expect(service.locale()).toBe('ar-EG');
    expect(service.direction()).toBe('rtl');
    expect(service.isRtl()).toBe(true);
    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(service.translate('app.brand')).toBe('أوربت ماركت');
  });

  it('supports configuring an initial locale via provideOrbitLocale', () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideOrbitLocale('en')],
    });

    const service = TestBed.inject(LocaleService);
    const doc = TestBed.inject(DOCUMENT);

    expect(service.locale()).toBe('en');
    expect(service.direction()).toBe('ltr');
    expect(doc.documentElement.lang).toBe('en');
    expect(doc.documentElement.dir).toBe('ltr');
  });

  it('maintains 100% translation key parity between ar-EG and en', () => {
    const arKeys = Object.keys(TRANSLATIONS['ar-EG']).sort();
    const enKeys = Object.keys(TRANSLATIONS['en']).sort();

    expect(arKeys).toEqual(enKeys);
    for (const key of arKeys) {
      expect(
        TRANSLATIONS['ar-EG'][
          key as keyof (typeof TRANSLATIONS)['ar-EG']
        ].trim().length,
      ).toBeGreaterThan(0);
      expect(
        TRANSLATIONS['en'][key as keyof (typeof TRANSLATIONS)['en']].trim()
          .length,
      ).toBeGreaterThan(0);
    }
  });
});
