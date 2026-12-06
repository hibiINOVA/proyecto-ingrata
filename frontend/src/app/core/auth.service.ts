import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { BehaviorSubject, map, Observable, tap } from 'rxjs';
import { ConfigService } from './config.service';
import { LoginResponse, UsuarioSesion } from './models';
const CLAVE_TOKEN = 'ingrata_token';
const CLAVE_REFRESH = 'ingrata_refresh';
const CLAVE_USUARIO = 'ingrata_usuario';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly estado = new BehaviorSubject<{ token: string | null; usuario: UsuarioSesion | null }>(
    this.leer()
  );

  readonly sesion$ = this.estado.asObservable();
  readonly usuario$ = this.estado.pipe(map((estado) => estado.usuario));

  constructor(private readonly http: HttpClient, private readonly config: ConfigService) {}

  get token(): string | null {
    return this.estado.value.token;
  }

  get usuario(): UsuarioSesion | null {
    return this.estado.value.usuario;
  }

  get esAdministrador(): boolean {
    return this.estado.value.usuario?.rol === 'Administrador';
  }

  get esAlmacenista(): boolean {
    return this.estado.value.usuario?.rol === 'Almacenista';
  }

  get esBarra(): boolean {
    return this.estado.value.usuario?.rol === 'Barra';
  }

  get esSocio(): boolean {
    return this.estado.value.usuario?.rol === 'Socio';
  }

  get puedeRegistrarMovimientos(): boolean {
    return this.esAdministrador || this.esAlmacenista;
  }

  get puedeGestionarCatalogo(): boolean {
    return this.esAdministrador;
  }

  get puedeGestionarUsuarios(): boolean {
    return this.esAdministrador;
  }

  get autenticado(): boolean {
    return !!this.estado.value.token;
  }

  login(identificador: string, password: string): Observable<LoginResponse> {
    return this.http
      .post<LoginResponse>(`${this.config.apiUrl}/api/auth/login`, { identificador, password })
      .pipe(
        tap((respuesta) => {
          localStorage.setItem(CLAVE_TOKEN, respuesta.token);
          localStorage.setItem(CLAVE_REFRESH, respuesta.refreshToken);
          localStorage.setItem(CLAVE_USUARIO, JSON.stringify(respuesta.usuario));
          this.estado.next({ token: respuesta.token, usuario: respuesta.usuario });
        })
      );
  }

  refresh(): Observable<LoginResponse> {
    const refreshToken = localStorage.getItem(CLAVE_REFRESH);
    if (!refreshToken) {
      throw new Error('No hay token de refresh.');
    }
    return this.http
      .post<LoginResponse>(`${this.config.apiUrl}/api/auth/refresh`, { refreshToken })
      .pipe(
        tap((respuesta) => {
          localStorage.setItem(CLAVE_TOKEN, respuesta.token);
          localStorage.setItem(CLAVE_REFRESH, respuesta.refreshToken);
          this.estado.next({ token: respuesta.token, usuario: respuesta.usuario });
        })
      );
  }

  cambiarContrasena(contrasenaActual: string, nuevaContrasena: string): Observable<{ mensaje: string }> {
    return this.http.post<{ mensaje: string }>(
      `${this.config.apiUrl}/api/auth/cambiar-contrasena`,
      { contrasenaActual, nuevaContrasena }
    );
  }

  logout(): void {
    const token = this.token;
    if (token) {
      this.http
        .post(`${this.config.apiUrl}/api/auth/logout`, {})
        .subscribe({ error: () => void 0 });
    }
    this.limpiar();
  }

  limpiar(): void {
    localStorage.removeItem(CLAVE_TOKEN);
    localStorage.removeItem(CLAVE_REFRESH);
    localStorage.removeItem(CLAVE_USUARIO);
    this.estado.next({ token: null, usuario: null });
  }

  private leer(): { token: string | null; usuario: UsuarioSesion | null } {
    const token = localStorage.getItem(CLAVE_TOKEN);
    const usuarioTexto = localStorage.getItem(CLAVE_USUARIO);
    let usuario: UsuarioSesion | null = null;
    if (usuarioTexto) {
      try {
        usuario = JSON.parse(usuarioTexto) as UsuarioSesion;
      } catch {
        usuario = null;
      }
    }
    return { token, usuario };
  }
}
