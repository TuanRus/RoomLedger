import { monthLabel, parseReading, toOpening } from './opening-readings';

describe('opening readings helpers', () => {
  it('names the start month the way the landlord reads it', () => {
    expect(monthLabel('2026-10')).toBe('Tháng 10/2026');
    expect(monthLabel(null)).toBe('');
  });

  it('accepts a whole number of up to 9 digits only', () => {
    expect(parseReading(' 1204 ')).toBe(1204);
    expect(parseReading('0')).toBe(0);
    for (const bad of ['', '-1', '12.5', '1e3', 'abc', '1234567890']) expect(parseReading(bad)).toBeNull();
  });

  it('turns a missing opening into an empty one', () => {
    expect(toOpening(undefined).status).toBeNull();
    expect(toOpening({ period: '2026-10', electricity: 1, water: 2, status: 'CONFIRMED' }).status).toBe('CONFIRMED');
  });
});
