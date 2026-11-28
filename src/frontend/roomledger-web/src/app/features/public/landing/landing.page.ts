import { DOCUMENT } from '@angular/common';
import { Component, afterNextRender, inject, signal } from '@angular/core';
import { FormField, form, required, validate } from '@angular/forms/signals';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';

import { environment } from '../../../../environments/environment';
import { AuthService } from '../../../core/auth/auth.service';
import { Icon } from '../../../shared/ui/icon';
import { isEmail } from '../../auth/shared/auth-rules';
import { HowStage } from './how-stage';

/**
 * LP-01: the public page that explains RoomLedger and starts a landlord sign-up.
 * With Cognito the sign-up form opens /register with the email filled in; with sample data it shows a "sent" state.
 */
@Component({
  selector: 'app-landing-page',
  imports: [FormField, RouterLink, Icon, HowStage],
  templateUrl: './landing.page.html',
  styleUrl: './landing.page.scss',
})
export class LandingPage {
  /** The /preview route only exists with sample data or in LocalDev (see app.routes.ts). */
  protected readonly showPreview = environment.localDev || environment.dataSource === 'sample';

  /** The sample invite token only exists with sample data; real tenants open the link from their email. */
  protected readonly sample = environment.dataSource === 'sample';

  private readonly document = inject(DOCUMENT);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly model = signal({ email: '' });
  protected readonly f = form(this.model, (p) => {
    required(p.email, { message: 'Nhập email để tạo tài khoản' });
    validate(p.email, ({ value }) => (value() && !isEmail(value()) ? { kind: 'email', message: 'Email chưa đúng dạng, ví dụ ten@vidu.vn' } : undefined));
  });
  protected readonly sentTo = signal<string | null>(null);
  protected readonly busy = signal(false);

  constructor() {
    // /#dang-ky (e.g. from the sign-in page): the router does not scroll to fragments, so do it here.
    const fragment = inject(ActivatedRoute).snapshot.fragment;
    afterNextRender(() => {
      if (fragment) this.scrollTo(fragment, fragment === 'dang-ky');
    });
  }

  protected scrollTo(id: string, focusSignup = false, event?: Event): void {
    event?.preventDefault();
    this.document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    if (focusSignup) this.document.getElementById('signup-email')?.focus({ preventScroll: true });
  }

  protected async signup(event: Event): Promise<void> {
    event.preventDefault();
    this.f().markAsTouched();
    if (this.f().invalid()) return;
    if (this.auth.enabled) {
      await this.router.navigate(['/register'], { queryParams: { email: this.model().email.trim() } });
      return;
    }
    this.busy.set(true);
    await new Promise((resolve) => setTimeout(resolve, 400));
    this.busy.set(false);
    this.sentTo.set(this.model().email.trim());
  }

  protected restart(): void {
    this.sentTo.set(null);
    this.model.set({ email: '' });
    this.f().reset();
  }
}
