import { Service, computed, signal } from '@angular/core';
import { Observable, Subscription, map, of, shareReplay, switchMap, tap } from 'rxjs';

import type { components } from '../../generated/api-types';
import { PagedResult } from '../../shared/models/api-response.model';
import { injectApi } from '../api/api-client';
import { SAMPLE_PERIOD } from './sample-ledger';

export type PropertyResponse = components['schemas']['PropertyResponse'];
export type CreatePropertyRequest = components['schemas']['CreatePropertyRequest'];
export type CreateRoomRequest = components['schemas']['CreateRoomRequest'];
export type RoomResponse = components['schemas']['RoomResponse'];
export type RoomReadingsResponse = components['schemas']['RoomReadingsResponse'];

/** From this day of the month the landlord is about to record the current month, so the app shows it. */
export const CURRENT_MONTH_FROM_DAY = 25;

/**
 * The period the landlord works on today. Meters are read on the 1st–3rd for the month before, so until the 24th
 * that is last month; from the 25th the landlord is getting ready to record this month's readings, so it is this month.
 * "2026-12-02" -> "2026-11", "2026-11-28" -> "2026-11", "2026-11-24" -> "2026-10", "2027-01-02" -> "2026-12".
 */
export function reviewPeriod(today: Date): string {
  const y = today.getFullYear();
  const m = today.getMonth() + 1;
  if (today.getDate() >= CURRENT_MONTH_FROM_DAY) return `${y}-${String(m).padStart(2, '0')}`;
  return m === 1 ? `${y - 1}-12` : `${y}-${String(m - 1).padStart(2, '0')}`;
}

/** "2026-11" -> "2026-10"; "2026-01" -> "2025-12". */
export function periodBefore(period: string): string {
  const [y, m] = period.split('-').map(Number);
  return m === 1 ? `${y - 1}-12` : `${y}-${String(m - 1).padStart(2, '0')}`;
}

/** How many months the landlord can pick when recording readings: this period and the 5 before it. */
export const PERIOD_CHOICES = 6;

/** The period and the ones before it, newest first: "2026-11" -> ["2026-11", "2026-10", …]. */
export function periodsUpTo(period: string, count = PERIOD_CHOICES): string[] {
  const out = [period];
  while (out.length < count) out.push(periodBefore(out[out.length - 1]));
  return out;
}

/**
 * The landlord's property and its rooms, shared by every landlord screen (GET /properties, GET /properties/{id}/rooms).
 * API mode only: with sample data `property` stays null and `rooms` empty, the sample stores keep their own data.
 */
@Service()
export class LandlordPropertyStore {
  private readonly api = injectApi();
  /** True with sample data: demo controls and sample values may show. */
  readonly sample = !this.api;

  /** The period the landlord works on (invoices, capture, review): see reviewPeriod, or the sample period. */
  readonly period = signal(this.api ? reviewPeriod(new Date()) : SAMPLE_PERIOD);

  readonly property = signal<PropertyResponse | null>(null);
  readonly rooms = signal<RoomResponse[]>([]);
  /** 'idle' before the first load; sample data is always 'ready'. */
  readonly status = signal<'idle' | 'loading' | 'ready' | 'error'>(this.api ? 'idle' : 'ready');
  readonly error = signal<string | null>(null);
  /** True once the room list has arrived (the property name can show before that). */
  readonly roomsLoaded = signal(false);

  /** API mode, loaded, and the landlord has no property: every landlord page says so. */
  readonly missing = computed(() => !this.sample && this.status() === 'ready' && !this.property());
  readonly propertyId = computed(() => this.property()?.propertyId ?? null);
  readonly occupiedCount = computed(() => this.rooms().filter((r) => r.status === 'OCCUPIED').length);
  readonly vacantCount = computed(() => this.rooms().filter((r) => r.status === 'VACANT').length);
  readonly tenantNameByRoomId = computed(() => {
    const map = new Map<string, string>();
    for (const r of this.rooms()) if (r.roomId && r.tenantName) map.set(r.roomId, r.tenantName);
    return map;
  });
  readonly roomByCode = computed(() => new Map(this.rooms().flatMap((r) => (r.code ? [[r.code, r] as const] : []))));
  readonly roomById = computed(() => new Map(this.rooms().flatMap((r) => (r.roomId ? [[r.roomId, r] as const] : []))));

  /** Counts room reloads, so a store that built something from the rooms can tell its copy is old. */
  readonly roomsRevision = signal(0);

  private property$: Observable<PropertyResponse | null> | null = null;
  private rooms$: Observable<RoomResponse[]> | null = null;
  private readings$: Observable<RoomReadingsResponse[]> | null = null;
  private loading: Subscription | null = null;

  constructor() {
    this.load();
  }

  /**
   * The landlord's first property, requested once and shared by every store that needs its id.
   * Emits null when the landlord has no property. After an error the next call asks again.
   */
  loadedProperty(): Observable<PropertyResponse | null> {
    const api = this.api;
    if (!api) return of(null);
    this.property$ ??= api.get<PagedResult<PropertyResponse>>('/properties', { limit: 1 }).pipe(
      map((page) => page.items[0] ?? null),
      tap((p) => this.property.set(p)),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    return this.property$;
  }

  /** The property's rooms, requested once together with the property and shared. */
  loadedRooms(): Observable<RoomResponse[]> {
    const api = this.api;
    if (!api) return of([]);
    this.rooms$ ??= this.loadedProperty().pipe(
      switchMap((p) => (p?.propertyId ? api.getAll<RoomResponse>(`/properties/${p.propertyId}/rooms`) : of<RoomResponse[]>([]))),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    return this.rooms$;
  }

  /**
   * The readings of the working period for the whole property (GET /properties/{id}/meter-readings), requested once
   * and shared by the review and capture screens. The cache is dropped after an error and by invalidateReadings(),
   * which whoever changes readings (a poll that saw the AI result, an approval) or reloads a screen calls.
   */
  loadedReadings(): Observable<RoomReadingsResponse[]> {
    const api = this.api;
    if (!api) return of([]);
    this.readings$ ??= this.loadedProperty().pipe(
      switchMap((p) =>
        p?.propertyId ? api.get<RoomReadingsResponse[]>(`/properties/${p.propertyId}/meter-readings`, { period: this.period() }) : of<RoomReadingsResponse[]>([]),
      ),
      tap({ error: () => (this.readings$ = null) }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    return this.readings$;
  }

  /** Months the landlord can record readings for (capture screen), newest first. */
  readonly periodChoices = computed(() => (this.api ? periodsUpTo(reviewPeriod(new Date())) : [SAMPLE_PERIOD]));

  /**
   * Switches capture and review to another month, for example a room let from last month whose readings were not
   * recorded yet. The screens holding readings reload them.
   */
  selectPeriod(period: string): void {
    if (period === this.period() || !this.periodChoices().includes(period)) return;
    this.period.set(period);
    this.invalidateReadings();
  }

  /** Counts the times the readings changed on the server (or may have), so each screen holding its own copy can tell it is old. */
  readonly readingsRevision = signal(0);

  /**
   * The next loadedReadings() asks the server again. Unless `notify` is false the revision moves on, and the screens
   * that hold a copy (review, capture) reload it.
   */
  invalidateReadings(notify = true): void {
    this.readings$ = null;
    if (notify) this.readingsRevision.update((n) => n + 1);
  }

  /** (Re)loads the property and its rooms; does nothing with sample data. */
  load(): void {
    const api = this.api;
    if (!api) return;
    this.loading?.unsubscribe();
    this.property$ = null;
    this.rooms$ = null;
    this.readings$ = null;
    // Recomputed here so a session that crosses into a new month moves on to the new period.
    this.period.set(reviewPeriod(new Date()));
    this.status.set('loading');
    this.error.set(null);
    this.roomsLoaded.set(false);
    this.loading = this.loadedRooms().subscribe({
        next: (rooms) => {
          this.rooms.set(rooms);
          this.roomsLoaded.set(true);
          this.roomsRevision.update((n) => n + 1);
          this.status.set('ready');
        },
        error: (err: unknown) => {
          this.property$ = null;
          this.rooms$ = null;
          this.error.set(err instanceof Error ? err.message : 'Không tải được nhà trọ.');
          this.status.set('error');
        },
      });
  }

  /**
   * API: creates the landlord's property (POST /properties), then reloads everything the landlord screens read from it.
   * Errors carry the server's Vietnamese message.
   */
  createProperty(request: CreatePropertyRequest): Observable<PropertyResponse> {
    const api = this.api;
    if (!api) throw new Error('createProperty needs the API');
    return api.post<PropertyResponse>('/properties', request).pipe(tap(() => this.load()));
  }

  /**
   * API: adds a room to the property (POST /properties/{id}/rooms), then reads the rooms again.
   * The sidebar's room count follows at once. Errors carry the server's Vietnamese message, e.g. the code is taken.
   */
  createRoom(request: CreateRoomRequest): Observable<RoomResponse> {
    const api = this.api;
    const id = this.propertyId();
    if (!api || !id) throw new Error('createRoom needs the API and a property');
    return api.post<RoomResponse>(`/properties/${id}/rooms`, request).pipe(
      tap(() => {
        this.property.update((p) => (p ? { ...p, roomCount: (p.roomCount ?? 0) + 1 } : p));
        this.reloadRooms();
      }),
    );
  }

  /** Reloads only the rooms (after an invite or a rent change). */
  reloadRooms(): void {
    const api = this.api;
    const id = this.propertyId();
    if (!api || !id) return;
    api.getAll<RoomResponse>(`/properties/${id}/rooms`).subscribe({
      next: (rooms) => {
        this.rooms.set(rooms);
        this.roomsRevision.update((n) => n + 1);
      },
      error: (err: unknown) => this.error.set(err instanceof Error ? err.message : 'Không tải được danh sách phòng.'),
    });
  }

  /** Replaces one room with the version the server just returned. */
  updateRoom(room: RoomResponse): void {
    this.rooms.update((list) => list.map((r) => (r.roomId === room.roomId ? { ...r, ...room } : r)));
  }
}
