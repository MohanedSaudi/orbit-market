import {
  formatMinorCurrency,
  formatMinorDecimal,
  getCurrencyMinorDecimals,
  parseMajorToMinorCurrency,
} from './currency.utils';

describe('currency.utils', () => {
  it('distinguishes 2-decimal (EGP, SAR, AED) and 3-decimal (KWD, BHD, JOD, OMR, TND) MENA currencies', () => {
    for (const code of ['EGP', 'SAR', 'AED']) {
      expect(getCurrencyMinorDecimals(code)).toBe(2);
      expect(formatMinorDecimal(12_550, code)).toBe('125.50');
      expect(formatMinorCurrency(12_550, code, 'en')).toContain('125.50');
      expect(parseMajorToMinorCurrency('125.50', code)).toBe(12_550);
      expect(parseMajorToMinorCurrency('1.255', code)).toBeNull();
    }

    for (const code of ['KWD', 'BHD', 'JOD', 'OMR', 'TND']) {
      expect(getCurrencyMinorDecimals(code)).toBe(3);
      expect(formatMinorDecimal(1_255, code)).toBe('1.255');
      expect(formatMinorCurrency(1_255, code, 'en')).toContain('1.255');
      expect(formatMinorCurrency(1_255, code, 'ar-EG')).toContain('1.255');
      expect(parseMajorToMinorCurrency('1.255', code)).toBe(1_255);
    }
  });
});
