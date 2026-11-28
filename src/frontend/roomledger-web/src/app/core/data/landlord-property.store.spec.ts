import { periodsUpTo } from './landlord-property.store';

describe('periodsUpTo', () => {
  it('lists the period and the five before it, newest first, across a year', () => {
    expect(periodsUpTo('2026-02')).toEqual(['2026-02', '2026-01', '2025-12', '2025-11', '2025-10', '2025-09']);
  });

  it('takes a count', () => {
    expect(periodsUpTo('2026-11', 2)).toEqual(['2026-11', '2026-10']);
  });
});
