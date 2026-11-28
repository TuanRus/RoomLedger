import { NgTemplateOutlet } from '@angular/common';
import { Component, DestroyRef, ElementRef, computed, effect, inject, linkedSignal, signal, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';

import { MeterKind } from '../../../core/data/models';
import { Viewport } from '../../../core/layout/viewport';
import { NumPipe, PeriodPipe, StampPipe, VndPipe } from '../../../shared/pipes/format.pipes';
import { Icon } from '../../../shared/ui/icon';
import { MeterPhoto } from '../../../shared/ui/meter-photo';
import { Receipt } from '../../../shared/ui/receipt';
import { StatusChip } from '../../../shared/ui/status-chip';
import { DayPipe } from '../../../shared/pipes/format.pipes';
import { LoadState } from '../shared/load-state';
import { LandlordInvoice } from './data/invoices.sample';
import { InvoiceGroup, LandlordInvoicesStore, PAID_UNDO_SECONDS } from './data/invoices.store';

type Filter = 'all' | InvoiceGroup;

/** `empty` says what an empty filter means for this landlord, not just that the list is empty. */
const FILTERS: { id: Filter; label: string; empty: string }[] = [
  { id: 'all', label: 'Tất cả', empty: 'Chưa có hóa đơn tháng này. Hóa đơn được tạo khi bạn duyệt chỉ số.' },
  { id: 'draft', label: 'Chưa gửi', empty: 'Đã gửi hết hóa đơn cho người thuê.' },
  { id: 'unpaid', label: 'Chưa thanh toán', empty: 'Không ai còn nợ hóa đơn đã gửi.' },
  { id: 'paid', label: 'Đã thanh toán', empty: 'Chưa ai trả tiền tháng này. Chọn hóa đơn rồi bấm "Đánh dấu đã thanh toán" khi nhận được tiền.' },
  { id: 'overdue', label: 'Quá hạn (tháng trước)', empty: 'Không có hóa đơn tháng trước nào còn nợ.' },
];

const INFO_SECONDS = 6;
/**
 * After an invoice is sent, "Đánh dấu đã thanh toán" takes the place of the send button. It stays off this long,
 * so a double click on "Gửi hóa đơn này" cannot mark the invoice paid as well.
 */
export const PAY_LOCK_SECONDS = 3;

interface Toast {
  text: string;
  /** What "Hoàn tác" reverts (mark paid, reminders); null for a plain notice. */
  undo: (() => void) | null;
  seconds: number;
}

/**
 * LL-05 / LL-05b / LL-05c / LL-05d (computer) and the phone layout of the same route:
 * send the period's drafts, see who has paid, mark an invoice paid (with undo) and remind tenants.
 * Payment happens outside the app; only the landlord marks an invoice paid.
 */
@Component({
  selector: 'app-landlord-invoices-page',
  imports: [MeterPhoto, NgTemplateOutlet, RouterLink, Icon, LoadState, Receipt, StatusChip, VndPipe, NumPipe, PeriodPipe, StampPipe, DayPipe],
  templateUrl: './invoices.page.html',
  styleUrl: './invoices.page.scss',
})
export class LandlordInvoicesPage {
  protected readonly store = inject(LandlordInvoicesStore);
  protected readonly viewport = inject(Viewport);

  private readonly vnd = new VndPipe();
  protected readonly filters = FILTERS;
  protected readonly emptyText = computed(() => FILTERS.find((f) => f.id === this.filter())?.empty ?? '');
  protected readonly filter = signal<Filter>('all');

  protected readonly visible = computed(() => {
    const f = this.filter();
    const list = this.store.invoices();
    return f === 'all' ? list : list.filter((i) => this.store.groupOf(i) === f);
  });

  /** Phone list: one section per group, in the order of the filters. */
  protected readonly groups = computed(() =>
    FILTERS.slice(1)
      .map((f) => ({ ...f, items: this.visible().filter((i) => this.store.groupOf(i) === f.id) }))
      .filter((g) => g.items.length > 0),
  );

  /**
   * Bulk reminder targets: only invoices already past their due date. Reminding the whole period right after
   * sending, before the due date, would nag tenants who still have days left to pay.
   */
  protected readonly remindable = computed(() => this.store.unpaid().filter((i) => this.store.overdueDays(i) > 0));

  protected readonly selectedId = linkedSignal<LandlordInvoice[], string | null>({
    source: this.store.invoices,
    computation: (list, previous) => {
      if (previous?.value && list.some((i) => i.invoiceId === previous.value)) return previous.value;
      if (this.viewport.isPhone()) return null;
      // The sample opens on P.204 (the disputed invoice of the mockups); with the API the first invoice of the list.
      return (this.store.sample ? list.find((i) => i.roomCode === 'P.204') : undefined)?.invoiceId ?? list[0]?.invoiceId ?? null;
    },
  });
  protected readonly selected = computed(() => this.store.invoices().find((i) => i.invoiceId === this.selectedId()) ?? null);

  protected readonly photo = signal<{ inv: LandlordInvoice; kind: MeterKind } | null>(null);
  private readonly photoDialog = viewChild<ElementRef<HTMLDialogElement>>('photoDialog');
  private readonly sendDialog = viewChild<ElementRef<HTMLDialogElement>>('sendDialog');
  private readonly remindDialog = viewChild<ElementRef<HTMLDialogElement>>('remindDialog');

  protected readonly toast = signal<Toast | null>(null);
  private toastTimer: ReturnType<typeof setInterval> | null = null;

  /** Invoices being sent or sent less than PAY_LOCK_SECONDS ago: "Đánh dấu đã thanh toán" is off for them. */
  private readonly payLocks = signal<ReadonlySet<string>>(new Set());
  private readonly lockTimers = new Set<ReturnType<typeof setTimeout>>();

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.clearToastTimer();
      this.lockTimers.forEach((t) => clearTimeout(t));
    });
    // With the API a list row has no lines yet: read the one the landlord opens.
    effect(() => {
      const inv = this.selected();
      if (inv?.detailPending) untracked(() => this.store.ensureDetail(inv.invoiceId));
    });
  }

  protected count(f: Filter): number {
    const c = this.store.counts();
    return f === 'all' ? c.all : c[f];
  }

  protected overdue(inv: LandlordInvoice): number {
    return this.store.groupOf(inv) === 'overdue' ? this.store.overdueDays(inv) : 0;
  }

  protected openSend(): void {
    this.sendDialog()?.nativeElement.showModal();
  }

  protected closeSend(): void {
    this.sendDialog()?.nativeElement.close();
  }

  protected reviewDrafts(): void {
    this.closeSend();
    this.filter.set('draft');
  }

  protected sendAll(): void {
    this.closeSend();
    this.filter.set('all');
    const ids = this.store.drafts().map((i) => i.invoiceId);
    this.lockPay(ids);
    if (this.store.sample) {
      const count = this.store.send();
      this.unlockPayLater(ids);
      if (count > 0) this.showToast(`Đã gửi ${count} hóa đơn tháng ${this.periodText()}.`);
      return;
    }
    this.store.sendByApi().subscribe({
      next: (count) => {
        if (count > 0) this.showToast(`Đã gửi ${count} hóa đơn tháng ${this.periodText()}.`);
      },
      complete: () => this.unlockPayLater(ids),
      error: () => this.unlockPayLater(ids),
    });
  }

  protected sendOne(inv: LandlordInvoice): void {
    if (this.store.sending()) return;
    const to = inv.tenantName ?? inv.roomCode;
    const ids = [inv.invoiceId];
    this.lockPay(ids);
    if (this.store.sample) {
      if (this.store.send(ids)) this.showToast(`Đã gửi hóa đơn ${inv.roomCode} cho ${to}.`);
      this.unlockPayLater(ids);
      return;
    }
    this.store.sendByApi(ids).subscribe({
      next: (count) => {
        if (count > 0) this.showToast(`Đã gửi hóa đơn ${inv.roomCode} cho ${to}.`);
      },
      complete: () => this.unlockPayLater(ids),
      error: () => this.unlockPayLater(ids),
    });
  }

  /** True while "Đánh dấu đã thanh toán" must stay off for this invoice (just sent). */
  protected payLocked(inv: LandlordInvoice): boolean {
    return this.payLocks().has(inv.invoiceId);
  }

  private lockPay(ids: string[]): void {
    this.payLocks.update((s) => new Set([...s, ...ids]));
  }

  /** Turns "Đánh dấu đã thanh toán" back on PAY_LOCK_SECONDS after the send settled. */
  private unlockPayLater(ids: string[]): void {
    const timer = setTimeout(() => {
      this.lockTimers.delete(timer);
      this.payLocks.update((s) => new Set([...s].filter((id) => !ids.includes(id))));
    }, PAY_LOCK_SECONDS * 1000);
    this.lockTimers.add(timer);
  }

  /** API: creates the draft invoices of the period from the approved readings (POST invoices:generate). */
  protected generate(): void {
    this.store.generate().subscribe({
      next: (res) => this.showToast(`Đã lập ${res.created?.length ?? 0} hóa đơn tháng ${this.periodText()}.`),
      error: (err: unknown) => this.store.error.set(err instanceof Error ? err.message : 'Chưa lập được hóa đơn.'),
    });
  }

  protected markPaid(inv: LandlordInvoice): void {
    if (this.payLocked(inv)) return;
    if (!this.store.markPaid(inv.invoiceId)) return;
    this.showToast(`${inv.roomCode} đã thanh toán ${this.money(inv.total)}.`, () => this.store.unmarkPaid(inv.invoiceId));
  }

  protected unmarkPaid(inv: LandlordInvoice): void {
    this.store.unmarkPaid(inv.invoiceId);
    this.showToast(`${inv.roomCode} trở về “Chưa thanh toán”. Người thuê được báo.`);
  }

  protected remind(inv: LandlordInvoice): void {
    this.sendReminders([inv], `Đã nhắc ${inv.tenantName ?? inv.roomCode} (${inv.roomCode}).`);
  }

  protected openRemind(): void {
    this.remindDialog()?.nativeElement.showModal();
  }

  protected closeRemind(): void {
    this.remindDialog()?.nativeElement.close();
  }

  protected remindAll(): void {
    const list = this.remindable();
    this.closeRemind();
    this.sendReminders(list, `Đã nhắc ${list.length} phòng quá hạn.`);
  }

  /** Reminders exist in sample data only (the API has no reminder endpoint); undo puts the old times back. */
  private sendReminders(list: LandlordInvoice[], text: string): void {
    const previous = Object.fromEntries(list.map((i) => [i.invoiceId, i.remindedAt]));
    if (!this.store.remind(list.map((i) => i.invoiceId))) return;
    this.showToast(`${text} Email gửi khi hết giờ hoàn tác.`, () => this.store.restoreReminders(previous));
  }

  protected readonly proofOpen = signal<LandlordInvoice | null>(null);
  private readonly proofDialog = viewChild<ElementRef<HTMLDialogElement>>('proofDialog');
  /** Invoices whose transfer photo link was already refreshed once after the image failed (the link lasts about an hour). */
  private readonly proofRefreshed = new Set<string>();

  protected openProof(inv: LandlordInvoice): void {
    this.proofOpen.set(inv);
    this.proofDialog()?.nativeElement.showModal();
  }

  protected closeProof(): void {
    this.proofDialog()?.nativeElement.close();
  }

  /** The transfer photo did not load (expired presigned link): read the invoice again once for a fresh link. */
  protected onProofError(inv: LandlordInvoice): void {
    if (this.proofRefreshed.has(inv.invoiceId)) return;
    this.proofRefreshed.add(inv.invoiceId);
    this.store.reloadInvoice(inv.invoiceId).subscribe({ error: () => undefined });
  }

  protected openPhoto(inv: LandlordInvoice, kind: MeterKind): void {
    this.photo.set({ inv, kind });
    this.photoDialog()?.nativeElement.showModal();
  }

  protected closePhoto(): void {
    this.photoDialog()?.nativeElement.close();
  }

  protected undo(): void {
    this.toast()?.undo?.();
    this.closeToast();
  }

  protected closeToast(): void {
    this.clearToastTimer();
    this.toast.set(null);
  }

  protected kindName(kind: MeterKind): string {
    return kind === 'ELECTRICITY' ? 'Điện' : 'Nước';
  }

  protected unit(kind: MeterKind): string {
    return kind === 'ELECTRICITY' ? 'kWh' : 'm³';
  }

  private periodText(): string {
    const [y, m] = this.store.period.split('-');
    return `${m}/${y}`;
  }

  private money(value: number): string {
    return this.vnd.transform(value);
  }

  private showToast(text: string, undo: (() => void) | null = null): void {
    this.clearToastTimer();
    this.toast.set({ text, undo, seconds: undo ? PAID_UNDO_SECONDS : INFO_SECONDS });
    this.toastTimer = setInterval(() => {
      const t = this.toast();
      if (!t || t.seconds <= 1) this.closeToast();
      else this.toast.set({ ...t, seconds: t.seconds - 1 });
    }, 1000);
  }

  private clearToastTimer(): void {
    if (this.toastTimer) clearInterval(this.toastTimer);
    this.toastTimer = null;
  }
}
