import { describe, expect, it } from 'vitest';
import { formatMoney, hasTooManyDecimals, toMajor, toMinor } from './money';

describe('money', () => {
  it('converts to minor units with each currency’s decimals', () => {
    expect(toMinor(12.5, 'EGP')).toBe(1250);
    expect(toMinor(1.234, 'KWD')).toBe(1234);
    expect(toMinor(500, 'JPY')).toBe(500);
  });

  it('is not fooled by floating point noise', () => {
    expect(toMinor(1.005, 'EGP')).toBe(101);
    expect(toMinor(0.1 + 0.2, 'USD')).toBe(30);
    expect(toMinor(-2.5, 'EGP')).toBe(-250);
  });

  it('converts back to major units', () => {
    expect(toMajor(123456, 'EGP')).toBe(1234.56);
    expect(toMajor(1234, 'KWD')).toBe(1.234);
  });

  it('spots amounts with too many decimals', () => {
    expect(hasTooManyDecimals(12.345, 'EGP')).toBe(true);
    expect(hasTooManyDecimals(12.34, 'EGP')).toBe(false);
    expect(hasTooManyDecimals(12.345, 'KWD')).toBe(false);
    expect(hasTooManyDecimals(1.5, 'JPY')).toBe(true);
  });

  it('formats with the currency code and its decimals', () => {
    // Intl puts a no-break space after the code so it never wraps away from the number.
    const plain = (text: string) => text.replace(/\u00a0/g, ' ');
    expect(plain(formatMoney(123456, 'EGP', 'en-US'))).toBe('EGP 1,234.56');
    expect(plain(formatMoney(1234, 'KWD', 'en-US'))).toBe('KWD 1.234');
    expect(plain(formatMoney(500, 'JPY', 'en-US'))).toBe('JPY 500');
  });
});
