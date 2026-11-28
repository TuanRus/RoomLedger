import { Component, inject, output, signal } from '@angular/core';
import { FieldTree, FormField, form, required, schema, validate } from '@angular/forms/signals';

import { LandlordPropertyStore } from '../../../core/data/landlord-property.store';
import { Icon } from '../../../shared/ui/icon';
import { moneyError, parseMoney } from '../settings/settings.model';

interface PropertyForm {
  name: string;
  address: string;
  electricityRate: string;
  waterRate: string;
  serviceFee: string;
}

const err = (message: string | null) => (message ? { kind: 'invalid', message } : undefined);

/** Same rules as the server (RoomService.ValidateProperty): name 1–100, address 1–255, rates at least 1 đ, service fee not negative. */
const propertySchema = schema<PropertyForm>((p) => {
  required(p.name, { message: 'Nhập tên nhà trọ.' });
  validate(p.name, ({ value }) => err(value().trim().length > 100 ? 'Tên nhà trọ tối đa 100 ký tự.' : null));
  required(p.address, { message: 'Nhập địa chỉ nhà trọ.' });
  validate(p.address, ({ value }) => err(value().trim().length > 255 ? 'Địa chỉ tối đa 255 ký tự.' : null));
  validate(p.electricityRate, ({ value }) => err(moneyError(value(), 'Giá điện', 1, 1_000_000_000)));
  validate(p.waterRate, ({ value }) => err(moneyError(value(), 'Giá nước', 1, 1_000_000_000)));
  validate(p.serviceFee, ({ value }) => err(moneyError(value(), 'Phí dịch vụ', 0, 1_000_000_000)));
});

/**
 * "Tạo nhà trọ đầu tiên": the form a new landlord fills in when the account has no property (API mode).
 * On success the property store reloads, so every landlord screen picks the new property up, then `created` fires.
 */
@Component({
  selector: 'app-create-property-form',
  imports: [FormField, Icon],
  template: `
    <form class="card stack" novalidate (submit)="submit($event)" aria-labelledby="cp-h">
      <h2 id="cp-h">Tạo nhà trọ đầu tiên</h2>
      <p class="muted">Nhập thông tin nhà trọ và đơn giá hiện tại. Bạn có thể sửa đơn giá sau trong Cài đặt.</p>

      <div class="field">
        <label for="cp-name">Tên nhà trọ</label>
        @let nameErr = errOf(f.name);
        <input class="input" [class.is-error]="nameErr" id="cp-name" autocomplete="off" placeholder="Nhà trọ Hoa Mai"
          [formField]="f.name" [attr.aria-invalid]="!!nameErr" [attr.aria-describedby]="nameErr ? 'cp-name-e' : null">
        @if (nameErr) { <span class="err" id="cp-name-e"><app-icon name="i-alert" size="sm" />{{ nameErr }}</span> }
      </div>

      <div class="field">
        <label for="cp-addr">Địa chỉ</label>
        @let addrErr = errOf(f.address);
        <input class="input" [class.is-error]="addrErr" id="cp-addr" autocomplete="street-address" placeholder="12 ngõ 34, Phường Dịch Vọng"
          [formField]="f.address" [attr.aria-invalid]="!!addrErr" [attr.aria-describedby]="addrErr ? 'cp-addr-e' : null">
        @if (addrErr) { <span class="err" id="cp-addr-e"><app-icon name="i-alert" size="sm" />{{ addrErr }}</span> }
      </div>

      <div class="field">
        <label for="cp-e">Giá điện</label>
        @let eErr = errOf(f.electricityRate);
        <div class="input" [class.is-error]="eErr">
          <input id="cp-e" inputmode="numeric" autocomplete="off" placeholder="3.500" [formField]="f.electricityRate" [attr.aria-invalid]="!!eErr" [attr.aria-describedby]="eErr ? 'cp-e-e' : null">
          <span class="unit">đ / kWh</span>
        </div>
        @if (eErr) { <span class="err" id="cp-e-e"><app-icon name="i-alert" size="sm" />{{ eErr }}</span> }
      </div>

      <div class="field">
        <label for="cp-w">Giá nước</label>
        @let wErr = errOf(f.waterRate);
        <div class="input" [class.is-error]="wErr">
          <input id="cp-w" inputmode="numeric" autocomplete="off" placeholder="18.000" [formField]="f.waterRate" [attr.aria-invalid]="!!wErr" [attr.aria-describedby]="wErr ? 'cp-w-e' : null">
          <span class="unit">đ / m³</span>
        </div>
        @if (wErr) { <span class="err" id="cp-w-e"><app-icon name="i-alert" size="sm" />{{ wErr }}</span> }
      </div>

      <div class="field">
        <label for="cp-s">Phí dịch vụ</label>
        @let sErr = errOf(f.serviceFee);
        <div class="input" [class.is-error]="sErr">
          <input id="cp-s" inputmode="numeric" autocomplete="off" [formField]="f.serviceFee" [attr.aria-invalid]="!!sErr" [attr.aria-describedby]="sErr ? 'cp-s-e' : 'cp-s-h'">
          <span class="unit">đ / tháng</span>
        </div>
        @if (sErr) { <span class="err" id="cp-s-e"><app-icon name="i-alert" size="sm" />{{ sErr }}</span> }
        @else { <span class="help" id="cp-s-h">Nhập 0 nếu không thu phí dịch vụ.</span> }
      </div>

      <div aria-live="polite">
        @if (error(); as message) {
          <p class="banner warn" role="alert"><app-icon name="i-alert" /><span>{{ message }}</span></p>
        }
      </div>
      <button type="submit" class="btn" [disabled]="saving()">{{ saving() ? 'Đang tạo…' : 'Tạo nhà trọ' }}</button>
    </form>
  `,
  styles: `
    :host { display: block; }
    .stack { display: grid; gap: 16px; }
    .stack > h2, .stack > p { margin: 0; }
  `,
})
export class CreatePropertyForm {
  private readonly store = inject(LandlordPropertyStore);

  /** Fires once the property is created and the property store has started reloading. */
  readonly created = output<void>();

  protected readonly model = signal<PropertyForm>({ name: '', address: '', electricityRate: '', waterRate: '', serviceFee: '0' });
  protected readonly f = form(this.model, propertySchema);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected errOf(field: FieldTree<string>): string | null {
    const s = field();
    return s.touched() && s.invalid() ? (s.errors()[0]?.message ?? 'Giá trị không hợp lệ.') : null;
  }

  protected submit(event: Event): void {
    event.preventDefault();
    if (this.saving()) return;
    if (this.f().invalid()) {
      for (const field of [this.f.name, this.f.address, this.f.electricityRate, this.f.waterRate, this.f.serviceFee]) field().markAsTouched();
      return;
    }
    const m = this.model();
    this.saving.set(true);
    this.error.set(null);
    this.store
      .createProperty({
        name: m.name.trim(),
        address: m.address.trim(),
        electricityRate: parseMoney(m.electricityRate) ?? 0,
        waterRate: parseMoney(m.waterRate) ?? 0,
        serviceFee: parseMoney(m.serviceFee) ?? 0,
      })
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.created.emit();
        },
        error: (e: unknown) => {
          this.saving.set(false);
          this.error.set(e instanceof Error ? e.message : 'Chưa tạo được nhà trọ, thử lại sau.');
        },
      });
  }
}
