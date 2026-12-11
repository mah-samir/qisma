import { describe, expect, it } from 'vitest';
import { MoneyPipe } from './money.pipe';

describe('MoneyPipe', () => {
  const pipe = new MoneyPipe();

  it('shows negative amounts with a minus sign', () => {
    expect(pipe.transform(-1250, 'EGP')).toMatch(/^−EGP\s12\.50$/);
  });

  it('can show the sign of a balance', () => {
    expect(pipe.transform(1250, 'EGP', true)).toMatch(/^\+EGP\s12\.50$/);
    expect(pipe.transform(0, 'EGP', true)).toMatch(/^EGP\s0\.00$/);
  });

  it('shows nothing for a missing amount', () => {
    expect(pipe.transform(null, 'EGP')).toBe('');
  });
});
