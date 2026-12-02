import { inject } from '@angular/core';
import { ActivatedRouteSnapshot, CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

export const authGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.autenticado ? true : router.createUrlTree(['/login']);
};

export const adminGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.autenticado) {
    return router.createUrlTree(['/login']);
  }
  return auth.esAdministrador ? true : router.createUrlTree(['/dashboard']);
};

export const rolGuard: CanActivateFn = (route: ActivatedRouteSnapshot) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.autenticado) {
    return router.createUrlTree(['/login']);
  }
  const roles = (route.data?.['roles'] as string[] | undefined) ?? [];
  const rolActual = auth.usuario?.rol ?? '';
  return roles.length === 0 || roles.includes(rolActual) ? true : router.createUrlTree(['/dashboard']);
};
