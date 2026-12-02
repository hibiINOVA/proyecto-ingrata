import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';
import { ErrorApi } from './models';

let refreshEnProgreso: Promise<string | null> | null = null;

function decodeJwtPayload(token: string): any {
  try {
    const parte = token.split('.')[1];
    if (!parte) return null;
    const decodificado = atob(parte.replace(/-/g, '+').replace(/_/g, '/'));
    return JSON.parse(decodificado);
  } catch {
    return null;
  }
}

function tokenEstaExpirado(token: string): boolean {
  const payload = decodeJwtPayload(token);
  if (!payload || !payload.exp) return false;
  return Date.now() >= payload.exp * 1000;
}

function obtenerRefresh(auth: AuthService): Promise<string | null> {
  if (refreshEnProgreso) return refreshEnProgreso;

  refreshEnProgreso = auth.refresh()
    .pipe(catchError(() => {
      refreshEnProgreso = null;
      return throwError(() => new Error('Refresh fallido'));
    }))
    .toPromise()
    .then(() => {
      refreshEnProgreso = null;
      return auth.token;
    })
    .catch(() => {
      refreshEnProgreso = null;
      return null;
    });

  return refreshEnProgreso;
}

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const router = inject(Router);

  const esLogin = req.url.includes('/api/auth/login');
  const esRefresh = req.url.includes('/api/auth/refresh');
  const token = auth.token;

  const hacerPeticion = (tokenParaUsar: string | null) => {
    const peticion = tokenParaUsar && !esLogin
      ? req.clone({ setHeaders: { Authorization: `Bearer ${tokenParaUsar}` } })
      : req;
    return next(peticion);
  };

  const manejarRefresh = () =>
    from(obtenerRefresh(auth)).pipe(
      switchMap((nuevoToken) => {
        if (nuevoToken) {
          return hacerPeticion(nuevoToken);
        }
        auth.limpiar();
        router.navigate(['/login']);
        return throwError(() => ({ codigo: 'SESION_EXPIRADA', mensaje: 'Sesión expirada.' }));
      })
    );

  const manejarError = (error: HttpErrorResponse) => {
    if (error.status === 401 && !esLogin && !esRefresh) {
      return manejarRefresh();
    }

    if (error.status === 401 && esRefresh) {
      auth.limpiar();
      router.navigate(['/login']);
    }

    let cuerpo: ErrorApi | null = null;
    if (error.error && typeof error.error === 'object' && 'mensaje' in error.error) {
      cuerpo = error.error as ErrorApi;
    }

    if (error.status === 0) {
      return throwError(() => ({
        codigo: 'SIN_CONEXION',
        mensaje: 'No se pudo conectar con el servidor. Verifique su conexión e intente de nuevo.',
        errores: undefined,
      } satisfies ErrorApi));
    }

    return throwError(() =>
      cuerpo ??
        ({
          codigo: 'ERROR',
          mensaje: `Ocurrió un error inesperado (${error.status}).`,
          errores: undefined,
        } satisfies ErrorApi))
  };

  if (token && !esLogin && tokenEstaExpirado(token)) {
    return manejarRefresh();
  }

  return hacerPeticion(token).pipe(catchError(manejarError));
};
