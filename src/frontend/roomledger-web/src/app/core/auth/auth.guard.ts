import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

import { AuthService, UserRole } from './auth.service';

/**
 * Lets a signed-in person with this role into the landlord or tenant area. Signed out goes to /login; the other
 * role goes to its own area. Sample data and LocalDev builds have no Cognito, so the guard lets everyone in.
 */
export function roleGuard(role: UserRole): CanActivateFn {
  return async () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.enabled) return true;
    const current = await auth.role();
    if (current === role) return true;
    if (current) return router.parseUrl(`/${current}`);
    return router.parseUrl('/login');
  };
}
