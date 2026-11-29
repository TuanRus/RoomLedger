import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { API_BASE_URL, DATA_SOURCE } from '../api/api.config';
import { TenantInvoiceStore } from './tenant-invoice.store';

const BASE = 'http://api.test/api/v1';
const ok = (data: unknown) => ({ success: true, message: 'OK', data });

function detail(id: string, period: string, status: string) {
  const line = { readingId: `${id}-r`, previous: 100, current: 160, usage: 60, rate: 3500, amount: 210000, photoUrl: null };
  return { invoiceId: id, tenancyId: 't', roomCode: 'P.204', propertyName: 'Nhà trọ', period, status, roomRent: 3500000, electricity: line, water: { ...line, rate: 20000, amount: 1200000 }, serviceFee: 100000, total: 5010000, sentAt: '2026-11-02T01:00:00Z', paidAt: null, disputes: [] };
}
const row = (id: string, period: string, status: string) => ({ invoiceId: id, period, status, total: 5010000, paidAt: null });

describe('TenantInvoiceStore with the API', () => {
  let store: TenantInvoiceStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: DATA_SOURCE, useValue: 'api' }, { provide: API_BASE_URL, useValue: BASE }],
    });
    store = TestBed.inject(TenantInvoiceStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('loads the list and reads only the newest invoice in full', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-09', 'PAID'), row('b', '2026-10', 'SENT'), row('c', '2026-08', 'PAID')] }));
    // One detail, not one per invoice.
    http.expectOne(`${BASE}/invoices/b`).flush(ok(detail('b', '2026-10', 'SENT')));
    http.expectNone(`${BASE}/invoices/a`);
    http.expectNone(`${BASE}/invoices/c`);

    expect(store.status()).toBe('ready');
    expect(store.history().map((h) => h.period)).toEqual(['2026-10', '2026-09', '2026-08']);
    expect(store.unpaidCount()).toBe(1);
    expect(store.latest()?.invoiceId).toBe('b');
    expect(store.detail('b')?.electricity.usage).toBe(60);
    expect(store.detail('b')?.dueDate).toBeNull();
    expect(store.detail('a')).toBeNull();
    expect(store.paymentOf('b')).toBeNull();
  });

  it('maps the due date of the invoice, null for an old invoice', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('b', '2026-10', 'SENT')] }));
    http.expectOne(`${BASE}/invoices/b`).flush(ok({ ...detail('b', '2026-10', 'SENT'), dueDate: '2026-11-10' }));
    expect(store.detail('b')?.dueDate).toBe('2026-11-10');
  });

  it('takes the payment details from the invoice being viewed', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('b', '2026-10', 'SENT')] }));
    const payment = { bankName: 'Vietcombank', accountNumber: '0123456789', accountHolder: 'LE THI LAN', transferNote: 'P204 T10', qrUrl: 'https://s3.test/qr.png' };
    http.expectOne(`${BASE}/invoices/b`).flush(ok({ ...detail('b', '2026-10', 'SENT'), payment }));
    expect(store.paymentOf('b')).toEqual({ bankName: 'Vietcombank', accountNumber: '0123456789', accountHolder: 'LE THI LAN', transferNote: 'P204 T10', qrImageUrl: 'https://s3.test/qr.png' });
    expect(store.paymentOf('other')).toBeNull();
  });

  it('reads an older invoice once, when a screen asks for it', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-09', 'PAID'), row('b', '2026-10', 'SENT')] }));
    http.expectOne(`${BASE}/invoices/b`).flush(ok(detail('b', '2026-10', 'SENT')));
    expect(store.detailStatus('a')).toBe('loading');

    store.ensureDetail('a');
    store.ensureDetail('a');
    http.expectOne(`${BASE}/invoices/a`).flush(ok(detail('a', '2026-09', 'PAID')));
    expect(store.detail('a')?.period).toBe('2026-09');
    expect(store.detailStatus('a')).toBe('ready');

    // Already read: no request. Not this tenant's invoice: no request either.
    store.ensureDetail('a');
    store.ensureDetail('zzz');
    expect(store.detailStatus('zzz')).toBe('missing');
  });

  it('shows the message of a failed detail read and asks again on retry', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-09', 'PAID'), row('b', '2026-10', 'SENT')] }));
    http.expectOne(`${BASE}/invoices/b`).flush(ok(detail('b', '2026-10', 'SENT')));

    store.ensureDetail('a');
    http.expectOne(`${BASE}/invoices/a`).flush({ success: false, message: 'Không có quyền xem hóa đơn', errorCode: 'FORBIDDEN', traceId: 't' }, { status: 403, statusText: 'Forbidden' });
    expect(store.detailStatus('a')).toBe('error');
    expect(store.detailError('a')).toBe('Không có quyền xem hóa đơn');
    // No retry loop: another ensureDetail does nothing until the tenant asks again.
    store.ensureDetail('a');
    store.ensureDetail('a', true);
    http.expectOne(`${BASE}/invoices/a`).flush(ok(detail('a', '2026-09', 'PAID')));
    expect(store.detailStatus('a')).toBe('ready');
  });

  it('reads the disputed invoices at start-up, whatever their age', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-09', 'DISPUTED'), row('b', '2026-10', 'SENT'), row('c', '2026-08', 'PAID')] }));
    http.expectOne(`${BASE}/invoices/a`).flush(ok(detail('a', '2026-09', 'DISPUTED')));
    http.expectOne(`${BASE}/invoices/b`).flush(ok(detail('b', '2026-10', 'SENT')));
    expect(store.details().map((d) => d.invoiceId)).toEqual(['b', 'a']);
    expect(store.unpaidCount()).toBe(2);
  });

  it('keeps the screen usable while older periods load, and reports one that failed without failing the rest', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-09', 'PAID'), row('b', '2026-10', 'SENT')] }));
    http.expectOne(`${BASE}/invoices/b`).flush(ok(detail('b', '2026-10', 'SENT')));
    store.ensureAllDetails();
    // The list is ready all along; only the older periods are still coming.
    expect(store.status()).toBe('ready');
    expect(store.detailsLoading()).toBe(1);
    http.expectOne(`${BASE}/invoices/a`).flush({ success: false, message: 'Lỗi tạm', errorCode: 'X', traceId: 't' }, { status: 500, statusText: 'Server Error' });
    expect(store.status()).toBe('ready');
    expect(store.detailsLoading()).toBe(0);
    expect(store.detailsError()).toBe('Lỗi tạm');
    expect(store.details().map((d) => d.invoiceId)).toEqual(['b']);

    store.retryFailedDetails();
    http.expectOne(`${BASE}/invoices/a`).flush(ok(detail('a', '2026-09', 'PAID')));
    expect(store.detailsError()).toBeNull();
    expect(store.details().map((d) => d.invoiceId)).toEqual(['b', 'a']);
  });

  it('shows the API error message', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(
      { success: false, message: 'Bạn cần đăng nhập', errorCode: 'UNAUTHORIZED', traceId: 't' },
      { status: 401, statusText: 'Unauthorized' },
    );
    expect(store.status()).toBe('error');
    expect(store.error()).toBe('Bạn cần đăng nhập');
  });

  it('has no meter schedule in API mode: nextCapture is null and the next period has no window', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-12', 'PAID')] }));
    http.expectOne(`${BASE}/invoices/a`).flush(ok(detail('a', '2026-12', 'PAID')));
    expect(store.nextCapture).toBeNull();
    expect(store.sample).toBe(false);
    expect(store.nextAfter('a')).toEqual({ kind: 'schedule', period: '2027-01', window: null });
  });

  it('points to the next period invoice from the list alone, without reading it', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-09', 'PAID'), row('b', '2026-10', 'SENT')] }));
    http.expectOne(`${BASE}/invoices/b`).flush(ok(detail('b', '2026-10', 'SENT')));
    expect(store.nextAfter('a')).toEqual({ kind: 'invoice', invoice: expect.objectContaining({ invoiceId: 'b', period: '2026-10' }) });
  });

  it('reloads one invoice with its disputes', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-10', 'SENT')] }));
    http.expectOne(`${BASE}/invoices/a`).flush(ok(detail('a', '2026-10', 'SENT')));
    expect(store.detail('a')?.disputes).toEqual([]);

    store.reloadInvoice('a').subscribe();
    http.expectOne(`${BASE}/invoices/a`).flush(
      ok({ ...detail('a', '2026-10', 'DISPUTED'), disputes: [{ disputeId: 'd1', readingId: 'a-r', reason: 'Sai số', status: 'OPEN', createdAt: '2026-11-03T01:00:00Z' }] }),
    );
    expect(store.detail('a')?.status).toBe('DISPUTED');
    expect(store.detail('a')?.disputes?.[0]).toEqual(expect.objectContaining({ disputeId: 'd1', status: 'OPEN', resolution: null }));
    expect(store.history()[0].status).toBe('DISPUTED');
    expect(store.unpaidCount()).toBe(1);
  });

  it('cancels a load that is still running when a new one starts', () => {
    store.load();
    const [first, second] = http.match(`${BASE}/invoices?limit=24`);
    expect(first.cancelled).toBe(true);
    second.flush(ok({ items: [row('a', '2026-10', 'SENT')] }));
    http.expectOne(`${BASE}/invoices/a`).flush(ok(detail('a', '2026-10', 'SENT')));
    expect(store.status()).toBe('ready');
    expect(store.history().map((h) => h.invoiceId)).toEqual(['a']);
  });

  it('keeps an invoice read earlier when the list says it has not changed', () => {
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-09', 'PAID'), row('b', '2026-10', 'SENT')] }));
    http.expectOne(`${BASE}/invoices/b`).flush(ok(detail('b', '2026-10', 'SENT')));
    store.load();
    http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('a', '2026-09', 'PAID'), row('b', '2026-10', 'SENT')] }));
    http.expectNone(`${BASE}/invoices/b`);
    expect(store.detail('b')).not.toBeNull();
  });

  describe('sendPaymentProof', () => {
    beforeEach(() => {
      http.expectOne(`${BASE}/invoices?limit=24`).flush(ok({ items: [row('b', '2026-10', 'SENT')] }));
      http.expectOne(`${BASE}/invoices/b`).flush(ok(detail('b', '2026-10', 'SENT')));
    });

    it('uploads: POST /uploads, PUT to the presigned URL, confirm, then the invoice shows the photo', async () => {
      const file = new File(['img'], 'ck.jpg', { type: 'image/jpeg' });
      const progress: number[] = [];
      store.sendPaymentProof('b', file).subscribe((p) => progress.push(p));
      const upload = await vi.waitFor(() => http.expectOne(`${BASE}/uploads`));
      expect(upload.request.body).toMatchObject({ targetType: 'INVOICE_PAYMENT', targetId: 'b', fileName: 'ck.jpg', contentType: 'image/jpeg', size: 3 });
      expect(upload.request.body.sha256).toHaveLength(44);
      upload.flush(ok({ fileId: 'f', uploadUrl: 'https://s3.test/in/key', method: 'PUT', headers: { 'Content-Type': 'image/jpeg' } }));
      http.expectOne('https://s3.test/in/key').flush('');
      http.expectOne(`${BASE}/invoices/b/payment-proof/confirm`).flush(
        ok({ ...detail('b', '2026-10', 'SENT'), paymentProofUrl: 'https://s3.test/proof.jpg', paymentProofAt: '2026-11-28T09:30:00Z' }),
      );
      expect(progress.at(-1)).toBe(100);
      expect(store.detail('b')?.paymentProofUrl).toBe('https://s3.test/proof.jpg');
      expect(store.detail('b')?.paymentProofAt).toBe('2026-11-28T09:30:00Z');
      expect(store.detail('b')?.status).toBe('SENT');
      expect(store.proofProgress()).toBeNull();
      expect(store.proofError()).toBeNull();
    });

    it('refuses a photo of the wrong type or over 10 MB without calling the API', () => {
      let msg = '';
      store.sendPaymentProof('b', new File(['x'], 'a.gif', { type: 'image/gif' })).subscribe({ error: (e: Error) => (msg = e.message) });
      expect(msg).toContain('PNG');
      expect(store.proofError()).toBe(msg);
      store.sendPaymentProof('b', new File([new Uint8Array(10 * 1024 * 1024 + 1)], 'a.png', { type: 'image/png' })).subscribe({ error: (e: Error) => (msg = e.message) });
      expect(msg).toContain('10 MB');
    });

    it('keeps the error message when the API refuses', async () => {
      store.sendPaymentProof('b', new File(['img'], 'ck.png', { type: 'image/png' })).subscribe({ error: () => undefined });
      const upload = await vi.waitFor(() => http.expectOne(`${BASE}/uploads`));
      upload.flush({ success: false, message: 'Hóa đơn không còn chờ thanh toán', errorCode: 'INVALID_STATE', traceId: 't' }, { status: 409, statusText: 'Conflict' });
      expect(store.proofError()).toBe('Hóa đơn không còn chờ thanh toán');
      expect(store.proofProgress()).toBeNull();
    });
  });
});
