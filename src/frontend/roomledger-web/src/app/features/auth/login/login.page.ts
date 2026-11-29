import { DOCUMENT, NgOptimizedImage } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormField, form, required, validate } from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';

import { AuthError, AuthService } from '../../../core/auth/auth.service';
import { Icon } from '../../../shared/ui/icon';
import { MeterDigits } from '../../../shared/ui/meter-digits';
import { AuthFrame } from '../shared/auth-frame';
import { isEmail, stubRoleFor } from '../shared/auth-rules';

/**
 * LL-01: sign-in for landlords and tenants (one Cognito users pool, told apart by role).
 * With the deployed API it signs in with Cognito (SRP) and goes to the area of the person's group. With sample data the
 * submit is the stub stubRoleFor (a password containing "sai" shows the wrong-credentials state).
 */
@Component({
  selector: 'app-login-page',
  imports: [NgOptimizedImage, FormField, RouterLink, Icon, MeterDigits, AuthFrame],
  templateUrl: './login.page.html',
  styleUrl: './login.page.scss',
})
export class LoginPage {
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  private readonly win = inject(DOCUMENT).defaultView;

  protected readonly model = signal({ email: '', password: '' });
  protected readonly f = form(this.model, (p) => {
    required(p.email, { message: 'Nhập email của bạn' });
    validate(p.email, ({ value }) => (value() && !isEmail(value()) ? { kind: 'email', message: 'Email chưa đúng dạng, ví dụ ten@vidu.vn' } : undefined));
    required(p.password, { message: 'Nhập mật khẩu' });
  });

  protected readonly showPassword = signal(false);
  protected readonly busy = signal(false);
  /** Error from the sign-in service (wrong email or password). */
  protected readonly authError = signal<string | null>(null);

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    this.authError.set(null);
    this.f().markAsTouched();
    if (this.f().invalid()) return;

    if (this.auth.enabled) {
      await this.cognitoSignIn();
      return;
    }

    this.busy.set(true);
    // Sample data stub: simulate the network round trip. A password containing "sai" shows the wrong-credentials state.
    await new Promise((resolve) => setTimeout(resolve, 500));
    this.busy.set(false);
    const { email, password } = this.model();
    if (password.toLowerCase().includes('sai')) {
      this.authError.set('Email hoặc mật khẩu chưa đúng. Kiểm tra lại, hoặc chọn “Quên mật khẩu?”.');
      return;
    }
    await this.router.navigateByUrl(stubRoleFor(email) === 'landlord' ? '/landlord' : '/tenant');
  }

  private async cognitoSignIn(): Promise<void> {
    const { email, password } = this.model();
    this.busy.set(true);
    try {
      const r = await this.auth.signIn(email, password);
      if (r.kind === 'confirm') {
        // Not confirmed yet: Cognito emails a new code; the register page asks for it and then signs in.
        await this.auth.resendCode(email);
        await this.router.navigate(['/register'], { queryParams: { email: email.trim(), step: 'code' } });
        return;
      }
      if (!r.role) {
        this.authError.set('Tài khoản chưa có vai trò chủ nhà hoặc người thuê. Thử đăng nhập lại sau ít phút.');
        return;
      }
      // A full load, so the stores start with this person's token instead of cached data.
      this.win?.location.assign(`/${r.role}`);
    } catch (err) {
      this.authError.set(err instanceof AuthError ? err.message : 'Không đăng nhập được, thử lại sau.');
    } finally {
      this.busy.set(false);
    }
  }
}
