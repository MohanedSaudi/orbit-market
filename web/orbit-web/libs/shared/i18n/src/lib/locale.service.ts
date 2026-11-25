import {
  computed,
  DOCUMENT,
  inject,
  Injectable,
  InjectionToken,
  Provider,
  signal,
} from '@angular/core';
import {
  DEFAULT_LOCALE,
  directionForLocale,
  SupportedLocale,
  TextDirection,
} from './locale.types';
import { TranslationKey, TRANSLATIONS } from './translations';

export const ORBIT_INITIAL_LOCALE = new InjectionToken<SupportedLocale>(
  'ORBIT_INITIAL_LOCALE',
);

export function provideOrbitLocale(locale: SupportedLocale): Provider {
  return {
    provide: ORBIT_INITIAL_LOCALE,
    useValue: locale,
  };
}

@Injectable({ providedIn: 'root' })
export class LocaleService {
  private readonly document = inject(DOCUMENT);
  private readonly initialLocale =
    inject(ORBIT_INITIAL_LOCALE, { optional: true }) ?? DEFAULT_LOCALE;

  private readonly activeLocale = signal<SupportedLocale>(this.initialLocale);

  readonly locale = this.activeLocale.asReadonly();
  readonly direction = computed<TextDirection>(() =>
    directionForLocale(this.activeLocale()),
  );
  readonly isRtl = computed(() => this.direction() === 'rtl');

  constructor() {
    this.syncDocument(this.initialLocale);
  }

  setLocale(locale: SupportedLocale): void {
    this.activeLocale.set(locale);
    this.syncDocument(locale);
  }

  toggleLocale(): void {
    this.setLocale(this.activeLocale() === 'ar-EG' ? 'en' : 'ar-EG');
  }

  translate(key: TranslationKey): string {
    return TRANSLATIONS[this.activeLocale()][key];
  }

  private syncDocument(locale: SupportedLocale): void {
    const html = this.document.documentElement;
    if (html) {
      html.lang = locale;
      html.dir = directionForLocale(locale);
    }
  }
}
