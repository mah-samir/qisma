import { describe, expect, it } from 'vitest';
import { allocate, previewSplit } from './split';

describe('allocate', () => {
  it('gives leftover units to the earliest members on a tie', () => {
    expect(allocate(10_000, [1, 1, 1])).toEqual([3334, 3333, 3333]);
  });

  it('gives leftover units to the largest remainders', () => {
    // 100 split 1:2:3 → 16.67, 33.33, 50 → 17, 33, 50
    expect(allocate(100, [1, 2, 3])).toEqual([17, 33, 50]);
  });

  it('always adds up to the total', () => {
    for (let total = 1; total < 2_000; total += 37) {
      for (const weights of [[1, 1, 1, 1, 1, 1, 1], [3, 7], [1, 2, 3, 4], [9999, 1]]) {
        const parts = allocate(total, weights);
        expect(parts.reduce((a, b) => a + b, 0)).toBe(total);
      }
    }
  });

  it('handles totals far beyond what a double can multiply safely', () => {
    const parts = allocate(9_000_000_000_000, [3333, 3333, 3334]);
    expect(parts.reduce((a, b) => a + b, 0)).toBe(9_000_000_000_000);
  });
});

describe('previewSplit', () => {
  it('splits equally', () => {
    const preview = previewSplit('equal', 100, 'EGP', 10_000, [1, 1, 1]);
    expect(preview.valid).toBe(true);
    expect(preview.amounts).toEqual([3334, 3333, 3333]);
  });

  it('shows what is left to assign for exact amounts', () => {
    const preview = previewSplit('exact', 300, 'EGP', 30_000, [100, 150]);
    expect(preview.valid).toBe(false);
    expect(preview.remaining).toBe(5_000);
    expect(preview.message).toBe('left to assign');
  });

  it('says when exact amounts go over the total', () => {
    const preview = previewSplit('exact', 300, 'EGP', 30_000, [200, 150]);
    expect(preview.remaining).toBe(-5_000);
    expect(preview.message).toBe('over the total');
  });

  it('maps exact amounts in a foreign currency onto the converted total', () => {
    // 120 USD at 48.50 = 5,820 EGP, split 20/100 USD
    const preview = previewSplit('exact', 120, 'USD', 582_000, [20, 100]);
    expect(preview.valid).toBe(true);
    expect(preview.amounts).toEqual([97_000, 485_000]);
  });

  it('needs percentages to make 100', () => {
    expect(previewSplit('percentage', 830, 'EGP', 83_000, [40, 30, 30]).valid).toBe(true);
    const short = previewSplit('percentage', 830, 'EGP', 83_000, [40, 30, 20]);
    expect(short.valid).toBe(false);
    expect(short.remaining).toBe(10);
  });

  it('splits by shares and refuses a zero share', () => {
    expect(previewSplit('shares', 15_000, 'EGP', 1_500_000, [2, 1, 1]).amounts).toEqual([750_000, 375_000, 375_000]);
    expect(previewSplit('shares', 100, 'EGP', 10_000, [1, 0]).valid).toBe(false);
  });

  it('needs at least one person', () => {
    expect(previewSplit('equal', 100, 'EGP', 10_000, []).valid).toBe(false);
  });
});
