import { AsyncPipe } from '@angular/common';
import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth.service';

@Component({
  selector: 'app-layout',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, AsyncPipe],
  template: `
    @if (auth.usuario$ | async; as usuario) {
      <div class="app-shell">
        <aside class="sidebar">
          <a class="marca marca-sidebar" routerLink="/dashboard" aria-label="Inventario Ingrata, ir al inventario">
            <span class="marca-logo">LI</span>
            <span><strong>Inventario</strong><small>La Ingrata</small></span>
          </a>

          <nav class="nav nav-principal" aria-label="Navegación principal">
            <a routerLink="/dashboard" routerLinkActive="activo" [routerLinkActiveOptions]="{ exact: true }">
              <span class="nav-icon" aria-hidden="true">IN</span><span>Inventario</span>
            </a>
            <a routerLink="/productos" routerLinkActive="activo">
              <span class="nav-icon" aria-hidden="true">PR</span><span>Productos</span>
            </a>
            @if (auth.puedeRegistrarMovimientos) {
              <a routerLink="/movimientos/nuevo" routerLinkActive="activo">
                <span class="nav-icon" aria-hidden="true">+</span><span>Nuevo movimiento</span>
              </a>
            }
            <a routerLink="/historial" routerLinkActive="activo">
              <span class="nav-icon" aria-hidden="true">HI</span><span>Historial</span>
            </a>
          </nav>

          @if (auth.esAdministrador) {
            <div class="nav-grupo">
              <span class="nav-etiqueta">Administración</span>
              <nav class="nav nav-secundaria" aria-label="Administración">
                <a routerLink="/marcas" routerLinkActive="activo">Marcas</a>
                <a routerLink="/categorias" routerLinkActive="activo">Categorías</a>
                <a routerLink="/usuarios" routerLinkActive="activo">Usuarios</a>
              </nav>
            </div>
          }

          <div class="sidebar-sesion">
            <span class="avatar" aria-hidden="true">{{ iniciales(usuario.nombreCompleto) }}</span>
            <span class="sesion-datos"><strong>{{ usuario.nombreCompleto }}</strong><small>{{ usuario.rol }}</small></span>
            <button type="button" class="btn-icon" aria-label="Cerrar sesión" title="Cerrar sesión" (click)="cerrarSesion()">Salir</button>
          </div>
        </aside>

        <header class="topbar">
          <a class="marca marca-mobile" routerLink="/dashboard" aria-label="Inventario Ingrata, ir al inventario">
            <span class="marca-logo">LI</span>
            <span><strong>Inventario</strong><small>La Ingrata</small></span>
          </a>
          <span class="estado-sistema"><i aria-hidden="true"></i>Sistema en línea</span>
          <div class="topbar-usuario">
            <span><strong>{{ usuario.nombreCompleto }}</strong><small>{{ usuario.rol }}</small></span>
            <span class="avatar" aria-hidden="true">{{ iniciales(usuario.nombreCompleto) }}</span>
          </div>
        </header>

        <main class="contenido" id="contenido-principal">
          <router-outlet />
        </main>

        <nav class="nav-mobile" aria-label="Navegación móvil">
          <a routerLink="/dashboard" routerLinkActive="activo" [routerLinkActiveOptions]="{ exact: true }"><span aria-hidden="true">IN</span>Inventario</a>
          <a routerLink="/productos" routerLinkActive="activo"><span aria-hidden="true">PR</span>Productos</a>
          @if (auth.puedeRegistrarMovimientos) {
            <a class="nav-mobile-principal" routerLink="/movimientos/nuevo" routerLinkActive="activo"><span aria-hidden="true">+</span>Movimiento</a>
          }
          <a routerLink="/historial" routerLinkActive="activo"><span aria-hidden="true">HI</span>Historial</a>
          @if (auth.esAdministrador) {
            <details class="nav-mobile-mas">
              <summary><span aria-hidden="true">•••</span>Más</summary>
              <div class="nav-mobile-menu">
                <a routerLink="/marcas">Marcas</a>
                <a routerLink="/categorias">Categorías</a>
                <a routerLink="/usuarios">Usuarios</a>
                <button type="button" (click)="cerrarSesion()">Cerrar sesión</button>
              </div>
            </details>
          } @else {
            <button type="button" class="nav-mobile-salir" (click)="cerrarSesion()"><span aria-hidden="true">SA</span>Salir</button>
          }
        </nav>
      </div>
    }
  `,
})
export class LayoutComponent {
  constructor(readonly auth: AuthService) {}

  iniciales(nombre: string): string {
    return nombre
      .trim()
      .split(/\s+/)
      .slice(0, 2)
      .map((parte) => parte.charAt(0).toUpperCase())
      .join('');
  }

  cerrarSesion(): void {
    this.auth.logout();
    window.location.href = '/login';
  }
}
