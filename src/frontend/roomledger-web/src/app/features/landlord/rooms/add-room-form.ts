import { Component, inject, input, output, signal } from '@angular/core';
import { FieldTree, FormField, form, required, schema, validate } from '@angular/forms/signals';

import { RoomResponse } from '../../../core/data/landlord-property.store';
import { Icon } from '../../../shared/ui/icon';
import { moneyError, parseMoney } from '../settings/settings.model';
import { RoomsStore } from './data/rooms.store';

interface RoomForm {
  code: string;
  monthlyRent: string;
}

const err = (message: string | null) => (message ? { kind: 'invalid', message } : undefined);

/** Same rules as the server (RoomService.ValidateRoom): code 1–20 characters, rent at least 1 đ. */
const roomSchema = schema<RoomForm>((p) => {
  required(p.code, { message: 'Nhập mã phòng, ví dụ P.101.' });
  validate(p.code, ({ value }) => err(value().trim().length > 20 ? 'Mã phòng tối đa 20 ký tự.' : null));
  validate(p.monthlyRent, ({ value }) => err(moneyError(value(), 'Giá thuê', 1, 1_000_000_000)));
});

/** "Thêm phòng": code and monthly rent of one new, empty room (API mode). */
@Component({
  selector: 'app-add-room-form',
  imports: [FormField, Icon],
  template: `
    <form class="card stack" novalidate (submit)="submit($event)" aria-labelledby="ar-h">
      <h2 id="ar-h">{{ first() ? 'Thêm phòng đầu tiên' : 'Thêm phòng' }}</h2>
      @if (first()) {
        <p class="muted">Sau khi thêm phòng, bấm Mời người thuê ở dòng phòng đó.</p>
      }

      <div class="field">
        <label for="ar-code">Mã phòng</label>
        @let codeErr = errOf(f.code);
        <input class="input" [class.is-error]="codeErr" id="ar-code" autocomplete="off" placeholder="P.101"
          [formField]="f.code" [attr.aria-invalid]="!!codeErr" [attr.aria-describedby]="codeErr ? 'ar-code-e' : null">
        @if (codeErr) { <span class="err" id="ar-code-e"><app-icon name="i-alert" size="sm" />{{ codeErr }}</span> }
      </div>

      <div class="field">
        <label for="ar-rent">Giá thuê</label>
        @let rentErr = errOf(f.monthlyRent);
        <div class="input" [class.is-error]="rentErr">
          <input id="ar-rent" inputmode="numeric" autocomplete="off" placeholder="2.500.000"
            [formField]="f.monthlyRent" [attr.aria-invalid]="!!rentErr" [attr.aria-describedby]="rentErr ? 'ar-rent-e' : null">
          <span class="unit">đ / tháng</span>
        </div>
        @if (rentErr) { <span class="err" id="ar-rent-e"><app-icon name="i-alert" size="sm" />{{ rentErr }}</span> }
      </div>

      <div aria-live="polite">
        @if (error(); as message) {
          <p class="banner warn" role="alert"><app-icon name="i-alert" /><span>{{ message }}</span></p>
        }
      </div>
      <div class="row-acts">
        <button type="submit" class="btn" [disabled]="saving()">{{ saving() ? 'Đang thêm…' : 'Thêm phòng' }}</button>
        @if (cancellable()) { <button type="button" class="btn sec" (click)="cancelled.emit()">Hủy</button> }
      </div>
    </form>
  `,
  styles: `
    :host { display: block; }
    .stack { display: grid; gap: 16px; }
    .stack > h2, .stack > p { margin: 0; }
    .row-acts { display: flex; gap: 8px; flex-wrap: wrap; }
  `,
})
export class AddRoomForm {
  private readonly store = inject(RoomsStore);

  /** The property has no rooms yet: the form is the main action and says what comes next. */
  readonly first = input(false);
  readonly cancellable = input(true);
  /** The room the server created, once the rooms are being read again. */
  readonly created = output<RoomResponse>();
  readonly cancelled = output<void>();

  protected readonly model = signal<RoomForm>({ code: '', monthlyRent: '' });
  protected readonly f = form(this.model, roomSchema);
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
      this.f.code().markAsTouched();
      this.f.monthlyRent().markAsTouched();
      return;
    }
    const m = this.model();
    this.saving.set(true);
    this.error.set(null);
    this.store.createRoom(m.code, parseMoney(m.monthlyRent) ?? 0).subscribe({
      next: (room) => {
        this.saving.set(false);
        this.created.emit(room);
      },
      error: (e: unknown) => {
        this.saving.set(false);
        this.error.set(e instanceof Error ? e.message : 'Chưa thêm được phòng, thử lại sau.');
      },
    });
  }
}
