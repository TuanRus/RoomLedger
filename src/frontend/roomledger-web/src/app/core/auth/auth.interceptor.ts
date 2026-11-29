import { inject } from '@angular/core';
import { HttpInterceptorFn } from '@angular/common/http';
import { from, switchMap } from 'rxjs';

import { API_BASE_URL, isApiRequest } from '../api/api.config';
import { AuthService } from './auth.service';

/** Adds the Cognito ID token to RoomLedger API requests (API Gateway's Cognito authorizer reads the ID token). */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);

  if (!isApiRequest(req.url, inject(API_BASE_URL))) {
    return next(req);
  }

  return from(auth.idToken()).pipe(
    switchMap((idToken) => (idToken ? next(req.clone({ setHeaders: { Authorization: `Bearer ${idToken}` } })) : next(req))),
  );
};
