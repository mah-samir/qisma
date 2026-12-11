import { SplitType } from './models';
import { toMinor } from './money';

/**
 * Splits a total into whole minor units in proportion to the weights, giving leftover units to the largest
 * remainders (ties to the earlier member). Same rule as the API's SplitAllocator, so the preview in the form
 * matches what gets saved to the piastre.
 */
export function allocate(totalMinor: number, weights: number[]): number[] {
  const sum = weights.reduce((a, b) => a + b, 0);
  if (weights.length === 0 || sum <= 0) {
    return weights.map(() => 0);
  }
  const total = BigInt(totalMinor);
  const big = weights.map((w) => BigInt(w));
  const bigSum = BigInt(sum);
  const parts = big.map((w) => (total * w) / bigSum);
  const remainders = big.map((w, i) => ({ i, r: (total * w) % bigSum }));
  let left = Number(total - parts.reduce((a, b) => a + b, 0n));
  remainders.sort((a, b) => (a.r === b.r ? a.i - b.i : a.r > b.r ? -1 : 1));
  for (const { i } of remainders) {
    if (left <= 0) break;
    parts[i] += 1n;
    left--;
  }
  return parts.map((p) => Number(p));
}

export interface SplitPreview {
  /** Each included member's share of the converted total, in group currency minor units. */
  amounts: number[];
  /** How much is still unassigned: an amount in the expense currency (exact) or percentage points. */
  remaining: number;
  valid: boolean;
  message: string | null;
}

/**
 * Live preview for the add-expense form. `values` are what the user typed per member: ignored for equal,
 * amounts in the expense currency for exact, percentages, or share counts.
 */
export function previewSplit(
  type: SplitType,
  amount: number,
  currency: string,
  convertedMinor: number,
  values: number[],
): SplitPreview {
  if (values.length === 0) {
    return { amounts: [], remaining: 0, valid: false, message: 'Pick at least one person to split with.' };
  }
  switch (type) {
    case 'equal':
      return { amounts: allocate(convertedMinor, values.map(() => 1)), remaining: 0, valid: true, message: null };
    case 'exact': {
      const minors = values.map((v) => toMinor(v || 0, currency));
      const left = toMinor(amount, currency) - minors.reduce((a, b) => a + b, 0);
      const amounts = allocate(convertedMinor, minors.map((m) => Math.max(m, 0)));
      return {
        amounts,
        remaining: left,
        valid: left === 0 && minors.every((m) => m >= 0),
        message: left === 0 ? null : left > 0 ? 'left to assign' : 'over the total',
      };
    }
    case 'percentage': {
      const hundredths = values.map((v) => Math.round((v || 0) * 100));
      const left = 10_000 - hundredths.reduce((a, b) => a + b, 0);
      return {
        amounts: allocate(convertedMinor, hundredths.map((h) => Math.max(h, 0))),
        remaining: left / 100,
        valid: left === 0 && hundredths.every((h) => h >= 0),
        message: left === 0 ? null : left > 0 ? 'left to assign' : 'over 100%',
      };
    }
    case 'shares': {
      const weights = values.map((v) => Math.round((v || 0) * 100));
      const valid = weights.every((w) => w > 0);
      return {
        amounts: allocate(convertedMinor, weights.map((w) => Math.max(w, 0))),
        remaining: 0,
        valid,
        message: valid ? null : 'Every share must be more than zero.',
      };
    }
  }
}
