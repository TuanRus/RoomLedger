import { NgOptimizedImage, NgTemplateOutlet } from '@angular/common';
import { Component, ElementRef, OnInit, computed, inject, input, signal, viewChild } from '@angular/core';
import { FormField, form, validate } from '@angular/forms/signals';
import { DomSanitizer } from '@angular/platform-browser';

import { OpeningKind, monthLabel } from '../../../core/data/opening-readings';
import { Viewport } from '../../../core/layout/viewport';
import { VndPipe } from '../../../shared/pipes/format.pipes';
import { Icon } from '../../../shared/ui/icon';
import { fileSize } from '../../landlord/contracts/contracts.model';
import { OPENING_REASON_MIN, REASON_MIN, TenantContractStore } from './tenant-contract.store';

/**
 * TN-10: the tenant reads the scanned contract and the terms the landlord typed in, then confirms them
 * or says what is wrong (at least 10 characters, sent to the landlord). Computer: scan left, terms right.
 * ?sample=confirmed shows the contract as already confirmed (sample data only).
 */
@Component({
  selector: 'app-tenant-contract-page',
  imports: [NgOptimizedImage, NgTemplateOutlet, FormField, Icon, VndPipe],
  templateUrl: './contract.page.html',
  styleUrl: './contract.page.scss',
})
export class TenantContractPage implements OnInit {
  readonly sample = input<string>(); // ?sample= (not ?state=, which the OIDC client reads as a sign-in callback)

  protected readonly store = inject(TenantContractStore);
  protected readonly viewport = inject(Viewport);
  protected readonly contract = this.store.contract;
  protected readonly decision = this.store.decision;
  protected readonly min = REASON_MIN;
  protected readonly size = fileSize;
  private readonly sanitizer = inject(DomSanitizer);
  /**
   * PDF scans embedded with the browser's own PDF viewer (whole document, its page buttons) on a computer.
   * Phones rarely render a PDF inside a page, so there they only get the "open in a new tab" card below.
   * Only links from the API (https presigned S3, or same-origin local dev) are trusted.
   */
  protected readonly pdfs = computed(() =>
    (this.contract()?.files ?? [])
      .filter((f) => !f.isImage && (f.url.startsWith('https://') || f.url.startsWith('/')))
      .map((f) => ({ ...f, embed: this.sanitizer.bypassSecurityTrustResourceUrl(`${f.url}#view=FitH`) })),
  );
  /** Files without a preview (PDF), plus extra images after the first: opened in a new tab. */
  protected readonly docs = computed(() => {
    const c = this.contract();
    return c ? c.files.filter((f) => !f.isImage || f.url !== c.scanUrl) : [];
  });

  /** "Không đúng" was pressed: show the reason field. */
  protected readonly rejecting = signal(false);
  protected readonly model = signal({ reason: '' });
  protected readonly f = form(this.model, (p) => {
    validate(p.reason, ({ value }) =>
      value().trim().length < REASON_MIN ? { kind: 'minLength', message: `Ghi ít nhất ${REASON_MIN} ký tự để chủ nhà biết chỗ nào chưa đúng.` } : undefined,
    );
  });

  /** Opening readings: "Khiếu nại" was pressed, which meter is disputed and why. */
  protected readonly opening = this.store.opening;
  protected readonly openingMonth = computed(() => monthLabel(this.opening().period));
  protected readonly openingMin = OPENING_REASON_MIN;
  protected readonly disputing = signal(false);
  protected readonly disputeKind = signal<OpeningKind>('ELECTRICITY');
  protected readonly disputeModel = signal({ reason: '' });
  protected readonly df = form(this.disputeModel, (p) => {
    validate(p.reason, ({ value }) =>
      value().trim().length < OPENING_REASON_MIN ? { kind: 'minLength', message: `Ghi ít nhất ${OPENING_REASON_MIN} ký tự để chủ nhà biết chỗ nào chưa đúng.` } : undefined,
    );
  });

  private readonly scanDialog = viewChild<ElementRef<HTMLDialogElement>>('scanDialog');
  private readonly reasonBox = viewChild<ElementRef<HTMLTextAreaElement>>('reasonBox');

  ngOnInit(): void {
    if (this.store.sample && this.sample() === 'confirmed') this.store.showConfirmed();
  }

  protected startReject(): void {
    this.rejecting.set(true);
    setTimeout(() => this.reasonBox()?.nativeElement.focus());
  }

  protected cancelReject(): void {
    this.rejecting.set(false);
    this.model.set({ reason: '' });
    this.f().reset();
  }

  protected sendReject(event: Event): void {
    event.preventDefault();
    this.f().markAsTouched();
    if (this.f().invalid()) return;
    if (!this.store.reject(this.model().reason)) return;
    // With the API the form stays open until the server accepted the reason (the page swaps to the REJECTED view then).
    if (this.store.sample) this.rejecting.set(false);
  }

  protected confirm(): void {
    this.store.confirm();
  }

  protected review(): void {
    this.cancelReject();
    this.store.reset();
  }

  protected startDispute(): void {
    this.disputing.set(true);
  }

  protected cancelDispute(): void {
    this.disputing.set(false);
    this.disputeModel.set({ reason: '' });
    this.df().reset();
  }

  protected sendDispute(event: Event): void {
    event.preventDefault();
    this.df().markAsTouched();
    if (this.df().invalid()) return;
    if (this.store.disputeOpening(this.disputeKind(), this.disputeModel().reason)) this.disputing.set(false);
  }

  protected confirmOpening(): void {
    this.store.confirmOpening();
  }

  protected retry(): void {
    this.store.load();
  }

  protected openScan(): void {
    this.scanDialog()?.nativeElement.showModal();
  }

  protected closeScan(): void {
    this.scanDialog()?.nativeElement.close();
  }
}
