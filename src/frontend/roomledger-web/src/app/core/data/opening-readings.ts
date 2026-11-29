import type { components } from '../../generated/api-types';

type OpeningReadingsResponse = components['schemas']['OpeningReadingsResponse'];

/** Where the tenant's answer to the opening readings stands; null means the landlord has not entered them yet. */
export type OpeningStatus = NonNullable<OpeningReadingsResponse['status']>;
export type OpeningKind = 'ELECTRICITY' | 'WATER';

/**
 * The electricity and water readings written in the contract (OpeningReadingsResponse), with a photo of each meter.
 * They belong to the month the tenancy starts: that month is the baseline, monthly readings begin the month after.
 */
export interface OpeningReadings {
  /** "YYYY-MM" of the start date, or null when the contract has no start date yet. */
  period: string | null;
  electricity: number | null;
  water: number | null;
  electricityPhotoUrl: string | null;
  waterPhotoUrl: string | null;
  status: OpeningStatus | null;
  disputeKind: OpeningKind | null;
  disputeReason: string | null;
  respondedAt: string | null;
}

export const NO_OPENING: OpeningReadings = {
  period: null, electricity: null, water: null, electricityPhotoUrl: null, waterPhotoUrl: null,
  status: null, disputeKind: null, disputeReason: null, respondedAt: null,
};

/** TenancyDetailResponse.opening (or the answer of PUT / POST opening-readings) -> the UI shape. */
export function toOpening(o: OpeningReadingsResponse | null | undefined): OpeningReadings {
  if (!o) return NO_OPENING;
  return {
    period: o.period ?? null,
    electricity: o.electricity ?? null,
    water: o.water ?? null,
    electricityPhotoUrl: o.electricityPhotoUrl ?? null,
    waterPhotoUrl: o.waterPhotoUrl ?? null,
    status: o.status ?? null,
    disputeKind: o.disputeKind ?? null,
    disputeReason: o.disputeReason ?? null,
    respondedAt: o.respondedAt ?? null,
  };
}

/** "2026-10" -> "Tháng 10/2026"; empty when there is no period. */
export function monthLabel(period: string | null | undefined): string {
  const m = period ? /^(\d{4})-(\d{2})/.exec(period) : null;
  return m ? `Tháng ${m[2]}/${m[1]}` : '';
}

export const kindLabel = (k: OpeningKind): string => (k === 'ELECTRICITY' ? 'điện' : 'nước');

/** A meter reading typed as a whole number of at most 9 digits; null when it is not one. */
export function parseReading(text: string): number | null {
  const t = text.trim();
  return /^\d{1,9}$/.test(t) ? Number(t) : null;
}
