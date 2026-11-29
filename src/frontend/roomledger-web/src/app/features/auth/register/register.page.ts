import { DOCUMENT } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormField, form, readonly, required, validate } from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { ApiError, injectApi } from '../../../core/api/api-client';
import { AuthError, AuthService } from '../../../core/auth/auth.service';
import { Icon } from '../../../shared/ui/icon';
import { AuthFrame } from '../shared/auth-frame';
import { isEmail, isStrongPassword, maskEmail } from '../shared/auth-rules';
import { PasswordRules } from '../shared/password-rules';
import { RESEND_SECONDS } from '../forgot-password/forgot-password.page';

type Step = 'details' | 'code' | 'finishing';

/**
 * Creates a Cognito account (LP-01 landlord sign-up, TN-01 tenant from an invite), then asks for the 6-digit code
 * Cognito emails. After the code the person is signed in: a landlord goes to /landlord; with ?invite=<token> the
 * invite is accepted (POST /invites/{token}/accept) and the tenant goes to /tenant/home.
 * The post-confirmation Lambda puts the account in "tenant" when a valid invite exists for the same email, otherwise
 * in "landlord". So with ?invite the email comes from the invite (GET /invites/{token}) and is locked, and the token is
 * sent to the Lambda as clientMetadata on ConfirmSignUp; the person only types a name and a password.
 * Query parameters: email (prefill), invite (token), step=code (account exists but is not confirmed yet).
 */
@Component({
  selector: 'app-register-page',
  imports: [FormField, RouterLink, Icon, AuthFrame, PasswordRules],
  template: `
    <app-auth-frame [backTo]="invite() ? '/invite/' + invite() : '/'" backLabel="Quay lại">
      @switch (step()) {
        @case ('details') {
          @let em = f.email();
          @let nm = f.fullName();
          @let pw = f.password();
          <form class="form" novalidate (submit)="submit($event)">
            <div class="steps" role="img" aria-label="Bước 1 trên 2"><i class="on"></i><i></i></div>
            <div>
              <h1>{{ invite() ? 'Tạo tài khoản người thuê' : 'Tạo tài khoản chủ nhà' }}</h1>
              <p class="muted lead">
                @if (invite()) { Email là email chủ nhà đã mời, không đổi được. } Chúng tôi gửi một mã 6 số tới email để xác nhận.
              </p>
            </div>

            @if (error(); as msg) {
              <div class="banner err" role="alert"><app-icon name="i-alert" /><span>{{ msg }}</span></div>
            }

            <div class="field">
              <label for="rg-email">Email</label>
              <input class="input" id="rg-email" type="email" autocomplete="email" inputmode="email" placeholder="ten@vidu.vn"
                [formField]="f.email" [class.is-error]="em.touched() && em.invalid()"
                [attr.aria-invalid]="em.touched() && em.invalid()" [attr.aria-describedby]="em.touched() && em.invalid() ? 'rg-email-err' : null">
              @if (em.touched() && em.invalid()) {
                <span class="err" id="rg-email-err"><app-icon name="i-alert" size="sm" />{{ em.errors()[0].message }}</span>
              }
              @if (invite()) {
                <span class="help">@if (inviteEmailLoading()) { Đang lấy email từ lời mời… } @else { Email lời mời gửi tới, không đổi được. }</span>
              }
            </div>

            <div class="field">
              <label for="rg-name">Họ và tên</label>
              <input class="input" id="rg-name" type="text" autocomplete="name" placeholder="Nguyễn Văn An"
                [formField]="f.fullName" [class.is-error]="nm.touched() && nm.invalid()"
                [attr.aria-invalid]="nm.touched() && nm.invalid()" [attr.aria-describedby]="nm.touched() && nm.invalid() ? 'rg-name-err' : null">
              @if (nm.touched() && nm.invalid()) {
                <span class="err" id="rg-name-err"><app-icon name="i-alert" size="sm" />{{ nm.errors()[0].message }}</span>
              }
            </div>

            <div class="field">
              <label for="rg-pw">Mật khẩu</label>
              <input class="input" id="rg-pw" type="password" autocomplete="new-password"
                [formField]="f.password" [class.is-error]="pw.touched() && pw.invalid()"
                [attr.aria-invalid]="pw.touched() && pw.invalid()" aria-describedby="rg-rules">
              @if (pw.touched() && pw.invalid()) {
                <span class="err"><app-icon name="i-alert" size="sm" />{{ pw.errors()[0].message }}</span>
              }
            </div>
            <app-password-rules listId="rg-rules" [value]="model().password" [showErrors]="pw.touched()" />

            <button class="btn lg block" type="submit" [disabled]="busy() || inviteEmailLoading()">
              @if (busy()) { <span class="spin" aria-hidden="true"></span>Đang tạo tài khoản… } @else { Tạo tài khoản }
            </button>
            <p class="small muted center">Đã có tài khoản? <a routerLink="/login"><b>Đăng nhập</b></a></p>
          </form>
        }

        @case ('code') {
          @let cd = codeForm.code();
          <form class="form" novalidate (submit)="confirm($event)">
            <div class="steps" role="img" aria-label="Bước 2 trên 2"><i class="on"></i><i class="on"></i></div>
            <div>
              <h1>Nhập mã xác nhận</h1>
              <p class="muted lead">Mã 6 số đã gửi tới {{ maskedEmail() }}. Kiểm tra cả hộp thư rác.</p>
            </div>

            @if (error(); as msg) {
              <div class="banner err" role="alert"><app-icon name="i-alert" /><span>{{ msg }}</span></div>
            }

            <div class="field">
              <label for="rg-code">Mã 6 số</label>
              <div class="otp-wrap">
                <input id="rg-code" class="otp-input" type="text" inputmode="numeric" autocomplete="one-time-code"
                  [formField]="codeForm.code" (input)="onCodeInput($event)" (focus)="codeFocused.set(true)" (blur)="codeFocused.set(false)"
                  [attr.aria-invalid]="cd.touched() && cd.invalid()" [attr.aria-describedby]="cd.touched() && cd.invalid() ? 'rg-code-err rg-code-help' : 'rg-code-help'">
                <div class="otp" aria-hidden="true">
                  @for (d of codeBoxes(); track $index) {
                    <span [class.cur]="codeFocused() && ($index === codeModel().code.length || ($index === 5 && codeModel().code.length === 6))"
                      [class.bad]="cd.touched() && cd.invalid()">{{ d }}</span>
                  }
                </div>
              </div>
              @if (cd.touched() && cd.invalid()) {
                <span class="err" id="rg-code-err"><app-icon name="i-alert" size="sm" />{{ cd.errors()[0].message }}</span>
              }
              <span class="help" id="rg-code-help">
                @if (resendIn() > 0) {
                  @if (resent()) { Đã gửi lại mã. }
                  Không nhận được? Gửi lại sau <b class="ink2">{{ resendLabel() }}</b>
                } @else {
                  Không nhận được? <button type="button" class="linkbtn" (click)="resend()"><b>Gửi lại mã</b></button>
                }
              </span>
            </div>

            <button class="btn lg block" type="submit" [disabled]="busy()">
              @if (busy()) { <span class="spin" aria-hidden="true"></span>Đang xác nhận… } @else { Xác nhận }
            </button>
          </form>
        }

        @case ('finishing') {
          <div class="form" role="status">
            <p class="muted"><span class="spin" aria-hidden="true"></span> {{ invite() ? 'Đang nhận lời mời…' : 'Đang đăng nhập…' }}</p>
            @if (error(); as msg) {
              <div class="banner err" role="alert"><app-icon name="i-alert" /><span>{{ msg }}</span></div>
              <a class="btn sec lg block" routerLink="/login">Đăng nhập</a>
            }
          </div>
        }
      }

      <div art class="art card">
        <span class="lock"><app-icon name="i-mail" /></span>
        <h2>Xác nhận bằng email</h2>
        <p class="small muted">Mã 6 số chỉ dùng được một lần. Mật khẩu cần ít nhất 8 ký tự, có chữ hoa, chữ thường, số và ký tự đặc biệt.</p>
      </div>
    </app-auth-frame>
  `,
  styleUrl: '../forgot-password/forgot-password.page.scss',
})
export class RegisterPage implements OnInit {
  /** Query parameters (component input binding). */
  readonly email = input<string>();
  readonly invite = input<string>();
  readonly stepParam = input<string>(undefined, { alias: 'step' });

  private readonly auth = inject(AuthService);
  private readonly api = injectApi();
  private readonly router = inject(Router);
  private readonly win = inject(DOCUMENT).defaultView;

  protected readonly step = signal<Step>('details');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  /** True while the invited email is being read from GET /invites/{token}. */
  protected readonly inviteEmailLoading = signal(false);

  protected readonly model = signal({ email: '', fullName: '', password: '' });
  protected readonly f = form(this.model, (p) => {
    // A tenant must sign up with the invited email, otherwise the account becomes a landlord.
    readonly(p.email, () => !!this.invite());
    required(p.email, { message: 'Nhập email của bạn' });
    validate(p.email, ({ value }) => (value() && !isEmail(value()) ? { kind: 'email', message: 'Email chưa đúng dạng, ví dụ ten@vidu.vn' } : undefined));
    required(p.fullName, { message: 'Nhập họ và tên' });
    required(p.password, { message: 'Tạo mật khẩu' });
    validate(p.password, ({ value }) => (value() && !isStrongPassword(value()) ? { kind: 'weak', message: 'Mật khẩu chưa đủ các yêu cầu bên dưới' } : undefined));
  });
  protected readonly maskedEmail = computed(() => maskEmail(this.model().email));

  protected readonly codeModel = signal({ code: '' });
  protected readonly codeForm = form(this.codeModel, (p) => {
    validate(p.code, ({ value }) => (/^\d{6}$/.test(value()) ? undefined : { kind: 'code', message: 'Nhập đủ 6 số trong email' }));
  });
  protected readonly codeBoxes = computed(() => Array.from({ length: 6 }, (_, i) => this.codeModel().code[i] ?? ''));
  protected readonly codeFocused = signal(false);

  protected readonly resendIn = signal(0);
  protected readonly resendLabel = computed(() => `${Math.floor(this.resendIn() / 60)}:${String(this.resendIn() % 60).padStart(2, '0')}`);
  protected readonly resent = signal(false);
  private timer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stopTimer());
  }

  ngOnInit(): void {
    const email = this.email()?.trim() ?? '';
    if (email) this.model.update((m) => ({ ...m, email }));
    if (email && this.stepParam() === 'code') {
      this.step.set('code');
      this.startCountdown();
    }
    const token = this.invite();
    if (token && this.step() === 'details') void this.loadInviteEmail(token);
  }

  /** Fills the locked email field with the invited email. */
  private async loadInviteEmail(token: string): Promise<void> {
    const api = this.api;
    if (!api) return;
    this.inviteEmailLoading.set(true);
    try {
      const r = await firstValueFrom(api.get<{ email?: string }>(`/invites/${encodeURIComponent(token)}`));
      if (r.email) this.model.update((m) => ({ ...m, email: r.email! }));
      else this.error.set('Không lấy được email của lời mời. Mở lại link trong email chủ nhà gửi.');
    } catch (err) {
      this.error.set(err instanceof ApiError ? err.message : 'Không mở được lời mời, thử lại sau.');
    } finally {
      this.inviteEmailLoading.set(false);
    }
  }

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    this.error.set(null);
    this.f().markAsTouched();
    if (this.f().invalid()) return;
    if (!this.auth.enabled) {
      this.error.set('Bản này dùng dữ liệu mẫu nên không tạo tài khoản thật.');
      return;
    }
    const { email, password, fullName } = this.model();
    this.busy.set(true);
    try {
      await this.auth.signUp(email, password, fullName);
      this.step.set('code');
      this.startCountdown();
    } catch (err) {
      this.error.set(err instanceof AuthError ? err.message : 'Không tạo được tài khoản, thử lại sau.');
    } finally {
      this.busy.set(false);
    }
  }

  /** Keeps only digits (pasted "482 917" becomes "482917"). */
  protected onCodeInput(event: Event): void {
    this.error.set(null);
    const el = event.target as HTMLInputElement;
    const digits = el.value.replace(/\D/g, '').slice(0, 6);
    if (digits !== el.value) el.value = digits;
    this.codeModel.set({ code: digits });
  }

  protected async confirm(event: Event): Promise<void> {
    event.preventDefault();
    this.error.set(null);
    this.codeForm().markAsTouched();
    if (this.codeForm().invalid()) return;
    this.busy.set(true);
    let signedIn;
    try {
      signedIn = await this.auth.confirmSignUp(this.model().email, this.codeModel().code, this.invite());
    } catch (err) {
      this.error.set(err instanceof AuthError ? err.message : 'Không xác nhận được mã, thử lại sau.');
      this.busy.set(false);
      return;
    }
    this.busy.set(false);
    this.stopTimer();

    // The password is not in memory (page reloaded, or the code came from the sign-in screen after a reload).
    if (!signedIn || signedIn.kind !== 'signed-in') {
      await this.router.navigateByUrl('/login');
      return;
    }
    this.step.set('finishing');
    const token = this.invite();
    if (token) {
      // The Lambda did not accept the invite (other email, link used or expired): do not open the landlord area.
      if (signedIn.role !== 'tenant') {
        this.error.set('Tài khoản đã tạo nhưng chưa được nhận là người thuê (email khác email được mời, hoặc lời mời đã hết hạn). Nhờ chủ nhà gửi lại lời mời.');
        return;
      }
      await this.acceptInvite(token);
      return;
    }
    this.win?.location.assign(signedIn.role ? `/${signedIn.role}` : '/login');
  }

  protected async resend(): Promise<void> {
    if (this.resendIn() > 0) return;
    try {
      await this.auth.resendCode(this.model().email);
      this.resent.set(true);
      this.startCountdown();
    } catch (err) {
      this.error.set(err instanceof AuthError ? err.message : 'Không gửi lại được mã, thử lại sau.');
    }
  }

  private async acceptInvite(token: string): Promise<void> {
    const api = this.api;
    if (!api) return;
    try {
      await firstValueFrom(api.post(`/invites/${encodeURIComponent(token)}/accept`));
      this.win?.location.assign('/tenant/home');
    } catch (err) {
      this.error.set(
        err instanceof ApiError
          ? `${err.message} Tài khoản đã được tạo; đăng nhập rồi mở lại link lời mời.`
          : 'Không nhận được lời mời. Đăng nhập rồi mở lại link lời mời.',
      );
    }
  }

  private startCountdown(): void {
    this.stopTimer();
    this.resendIn.set(RESEND_SECONDS);
    this.timer = setInterval(() => {
      this.resendIn.update((s) => s - 1);
      if (this.resendIn() <= 0) this.stopTimer();
    }, 1000);
  }

  private stopTimer(): void {
    if (this.timer) clearInterval(this.timer);
    this.timer = null;
  }
}
