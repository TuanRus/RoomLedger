import { DOCUMENT } from '@angular/common';
import { Service, inject } from '@angular/core';
import { Amplify } from 'aws-amplify';
import {
  confirmResetPassword,
  confirmSignUp,
  fetchAuthSession,
  resendSignUpCode,
  resetPassword,
  signIn,
  signOut,
  signUp,
} from 'aws-amplify/auth';

import { environment } from '../../../environments/environment';

export type UserRole = 'landlord' | 'tenant';

/** Result of a sign-in: signed in with a role, or the account still needs the emailed code. */
export type SignInResult = { kind: 'signed-in'; role: UserRole | null } | { kind: 'confirm' };

/** A Cognito error turned into a sentence for the screen. `code` is the Cognito exception name. */
export class AuthError extends Error {
  constructor(
    readonly code: string,
    message: string,
  ) {
    super(message);
  }
}

const MESSAGES: Record<string, string> = {
  NotAuthorizedException: 'Email hoặc mật khẩu chưa đúng. Kiểm tra lại, hoặc chọn “Quên mật khẩu?”.',
  UserNotFoundException: 'Email hoặc mật khẩu chưa đúng. Kiểm tra lại, hoặc chọn “Quên mật khẩu?”.',
  UsernameExistsException: 'Email này đã có tài khoản. Hãy đăng nhập, hoặc chọn “Quên mật khẩu?”.',
  CodeMismatchException: 'Mã chưa đúng. Kiểm tra email mới nhất, hoặc gửi lại mã.',
  ExpiredCodeException: 'Mã đã hết hạn. Gửi lại mã rồi nhập mã mới.',
  InvalidPasswordException: 'Mật khẩu chưa đủ yêu cầu: ít nhất 8 ký tự, có chữ hoa, chữ thường, số và ký tự đặc biệt.',
  LimitExceededException: 'Bạn thử quá nhiều lần. Chờ vài phút rồi thử lại.',
  TooManyRequestsException: 'Bạn thử quá nhiều lần. Chờ vài phút rồi thử lại.',
  CodeDeliveryFailureException: 'Không gửi được email chứa mã. Thử lại sau.',
  UserLambdaValidationException: 'Không tạo được tài khoản lúc này. Thử lại sau.',
};

/** Errors from the post-confirmation Lambda (for example a timeout). Cognito has already confirmed the account. */
const TRIGGER_ERRORS = ['UserLambdaValidationException', 'UnexpectedLambdaException', 'InvalidLambdaResponseException'];

/**
 * ConfirmSignUp on an account that is already confirmed fails with NotAuthorizedException "User cannot be confirmed.
 * Current status is CONFIRMED". It happens when the first try reached Cognito but the screen got an error (the
 * post-confirmation Lambda was slow) and the person pressed again.
 */
function alreadyConfirmed(err: unknown): boolean {
  const e = err as { name?: string; message?: string } | null;
  return e?.name === 'NotAuthorizedException' && /CONFIRMED/i.test(e.message ?? '');
}

/** Waits this long at most for the post-confirmation Lambda to put a new account in a group. */
const ROLE_WAIT_MS = 30_000;
const ROLE_POLL_MS = 3_000;

function toAuthError(err: unknown): AuthError {
  const code = (err as { name?: string } | null)?.name ?? 'Unknown';
  return new AuthError(code, MESSAGES[code] ?? 'Có lỗi khi kết nối tới hệ thống đăng nhập. Thử lại sau.');
}

/** Groups in the ID token: the post-confirmation Lambda puts each user in "landlord" or "tenant". */
function roleOf(groups: unknown): UserRole | null {
  const list = Array.isArray(groups) ? groups : [];
  if (list.includes('landlord')) return 'landlord';
  if (list.includes('tenant')) return 'tenant';
  return null;
}

/**
 * Sign-up, sign-in (SRP) and passwords with the Cognito users pool, through Amplify Auth.
 * Only used when the app talks to the deployed API (dataSource 'api', not LocalDev). The session (tokens) is kept
 * by Amplify in localStorage and refreshed on demand by idToken().
 */
@Service()
export class AuthService {
  private readonly win = inject(DOCUMENT).defaultView;

  /** True when this build signs in with Cognito; sample data and LocalDev builds do not. */
  readonly enabled = !environment.localDev && environment.dataSource === 'api' && !!environment.cognito.userPoolId;

  /**
   * Password kept in memory between the sign-up form and the code step, so the user is signed in right after
   * confirming. Never stored.
   */
  private pending: { email: string; password: string } | null = null;

  constructor() {
    if (this.enabled) {
      Amplify.configure({
        Auth: { Cognito: { userPoolId: environment.cognito.userPoolId, userPoolClientId: environment.cognito.clientId } },
      });
    }
  }

  /** Creates the account. Cognito then emails a 6-digit code (confirmSignUp). */
  async signUp(email: string, password: string, fullName: string): Promise<void> {
    const username = email.trim().toLowerCase();
    try {
      await signUp({ username, password, options: { userAttributes: { email: username, name: fullName.trim() } } });
      this.pending = { email: username, password };
    } catch (err) {
      throw toAuthError(err);
    }
  }

  /**
   * Confirms the account with the emailed code, then signs in when the password is still in memory.
   * inviteToken goes to the post-confirmation Lambda as clientMetadata: without it the account is put in "landlord".
   * An account already confirmed, or a post-confirmation Lambda error (the account is confirmed anyway and Cognito
   * retries the Lambda), goes on to sign-in; the role is then awaited until the Lambda has put the account in a group.
   */
  async confirmSignUp(email: string, code: string, inviteToken?: string): Promise<SignInResult | null> {
    const username = email.trim().toLowerCase();
    try {
      await confirmSignUp({
        username,
        confirmationCode: code,
        options: inviteToken ? { clientMetadata: { inviteToken } } : undefined,
      });
    } catch (err) {
      const name = (err as { name?: string } | null)?.name ?? '';
      if (!alreadyConfirmed(err) && !TRIGGER_ERRORS.includes(name)) {
        // On this step NotAuthorizedException is not about the password.
        throw name === 'NotAuthorizedException'
          ? new AuthError(name, 'Không xác nhận được mã. Gửi lại mã rồi nhập mã mới, hoặc đăng nhập nếu đã xác nhận.')
          : toAuthError(err);
      }
    }
    const p = this.pending;
    this.pending = null;
    if (!p || p.email !== username) return null;
    const r = await this.signIn(username, p.password);
    return r.kind === 'signed-in' && !r.role ? { kind: 'signed-in', role: await this.waitForRole() } : r;
  }

  /** Refreshes the session until the ID token carries a group, or the wait runs out (null). */
  private async waitForRole(): Promise<UserRole | null> {
    const until = Date.now() + ROLE_WAIT_MS;
    while (Date.now() < until) {
      await new Promise((resolve) => setTimeout(resolve, ROLE_POLL_MS));
      try {
        const s = await fetchAuthSession({ forceRefresh: true });
        const role = roleOf(s.tokens?.idToken?.payload['cognito:groups']);
        if (role) return role;
      } catch {
        // keep waiting
      }
    }
    return null;
  }

  async resendCode(email: string): Promise<void> {
    try {
      await resendSignUpCode({ username: email.trim().toLowerCase() });
    } catch (err) {
      throw toAuthError(err);
    }
  }

  /** SRP sign-in. An unconfirmed account returns 'confirm' (Cognito sends a new code). */
  async signIn(email: string, password: string): Promise<SignInResult> {
    const username = email.trim().toLowerCase();
    try {
      // A session left from another person would make signIn fail with UserAlreadyAuthenticatedException.
      await signOut();
      const r = await signIn({ username, password });
      if (r.nextStep.signInStep === 'CONFIRM_SIGN_UP') {
        this.pending = { email: username, password };
        return { kind: 'confirm' };
      }
      if (!r.isSignedIn) throw new AuthError(r.nextStep.signInStep, 'Tài khoản cần thêm một bước đăng nhập chưa được hỗ trợ.');
      return { kind: 'signed-in', role: await this.role() };
    } catch (err) {
      throw err instanceof AuthError ? err : toAuthError(err);
    }
  }

  /** The current ID token (refreshed when it expired), or null when nobody is signed in. */
  async idToken(): Promise<string | null> {
    if (!this.enabled) return null;
    try {
      const s = await fetchAuthSession();
      return s.tokens?.idToken?.toString() ?? null;
    } catch {
      return null;
    }
  }

  /** Role of the signed-in person from the ID token groups, null when signed out or not in a group yet. */
  async role(): Promise<UserRole | null> {
    if (!this.enabled) return null;
    try {
      const s = await fetchAuthSession();
      return roleOf(s.tokens?.idToken?.payload['cognito:groups']);
    } catch {
      return null;
    }
  }

  /** Signs out and reloads the app at the landing page, so no store keeps the previous person's data. */
  async signOut(): Promise<void> {
    try {
      await signOut();
    } finally {
      this.win?.location.assign('/');
    }
  }

  /** Emails a code to reset the password. Unknown emails are not reported, so the screen moves on either way. */
  async forgotPassword(email: string): Promise<void> {
    try {
      await resetPassword({ username: email.trim().toLowerCase() });
    } catch (err) {
      const e = toAuthError(err);
      if (e.code !== 'UserNotFoundException') throw e;
    }
  }

  async confirmForgotPassword(email: string, code: string, newPassword: string): Promise<void> {
    try {
      await confirmResetPassword({ username: email.trim().toLowerCase(), confirmationCode: code, newPassword });
    } catch (err) {
      throw toAuthError(err);
    }
  }
}
