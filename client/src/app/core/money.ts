// Currencies the API accepts, with how many minor units each has (ISO 4217).
export const CURRENCIES: Record<string, number> = {
  EGP: 2, SAR: 2, AED: 2, USD: 2, EUR: 2, GBP: 2, QAR: 2, TRY: 2, MAD: 2,
  JOD: 3, KWD: 3, BHD: 3, OMR: 3,
  JPY: 0,
};

export const CURRENCY_CODES = Object.keys(CURRENCIES);

export function minorDigits(currency: string): number {
  return CURRENCIES[currency] ?? 2;
}

/** 12.5 EGP → 1250. Rounds half away from zero, as the API does. */
export function toMinor(major: number, currency: string): number {
  const factor = 10 ** minorDigits(currency);
  const scaled = Math.abs(major) * factor;
  // Undo binary floating point noise (1.005 * 100 = 100.49999…) before rounding.
  const rounded = Math.round(Number(scaled.toFixed(6)));
  return major < 0 ? -rounded : rounded;
}

export function toMajor(minor: number, currency: string): number {
  return minor / 10 ** minorDigits(currency);
}

const formatters = new Map<string, Intl.NumberFormat>();

/** 123456 EGP → "EGP 1,234.56" in the browser's language. */
export function formatMoney(minor: number, currency: string, locale?: string): string {
  const key = `${locale ?? ''}|${currency}`;
  let format = formatters.get(key);
  if (!format) {
    const digits = minorDigits(currency);
    format = new Intl.NumberFormat(locale, {
      style: 'currency',
      currency,
      currencyDisplay: 'code',
      minimumFractionDigits: digits,
      maximumFractionDigits: digits,
    });
    formatters.set(key, format);
  }
  return format.format(toMajor(minor, currency));
}

/** Whether a typed amount has more decimals than the currency allows (12.345 EGP). */
export function hasTooManyDecimals(major: number, currency: string): boolean {
  const factor = 10 ** minorDigits(currency);
  return Math.abs(Number((major * factor).toFixed(6)) - Math.round(major * factor)) > 1e-9;
}
