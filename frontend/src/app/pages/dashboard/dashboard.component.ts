import { Component, inject } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { debounceTime, Subscription } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { formatoLocal, hoyLocal, restarDiasLocal } from '../../core/fecha.util';
import { Dashboard, ErrorApi, ExistenciaProducto } from '../../core/models';
import { CategoryIconComponent } from '../../shared/category-icon.component';

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [ReactiveFormsModule, CategoryIconComponent],
  template: `
    <section class="pagina pagina-inventario" aria-labelledby="titulo-inventario">
      <header class="pagina-cabecera pagina-cabecera-editorial">
        <div>
          <span class="eyebrow">Control operativo</span>
          <h1 id="titulo-inventario">Inventario</h1>
          <p>Existencias actuales y actividad neta del periodo.</p>
        </div>
        @if (dashboard) {
          <span class="actualizacion"><i aria-hidden="true"></i>Actualizado {{ formatoLocal(dashboard.ahoraUtc) }}</span>
        }
      </header>

      @if (error) {
        <div class="alerta alerta-error alerta-con-accion" role="alert">
          <span>{{ error.mensaje }}</span>
          <button type="button" class="btn btn-secundario btn-sm" (click)="cargar()">Reintentar</button>
        </div>
      }

      @if (cargando && !dashboard) {
        <div class="tarjetas resumen-inventario" aria-label="Cargando resumen">
          @for (item of [1, 2, 3, 4]; track item) { <div class="card skeleton skeleton-kpi"></div> }
        </div>
      } @else if (dashboard) {
        <div class="tarjetas resumen-inventario" aria-label="Resumen del inventario">
          <article class="card tarjeta tarjeta-existencia">
            <span class="tarjeta-icono" aria-hidden="true">EX</span>
            <span class="tarjeta-etiqueta">Existencia total</span>
            <strong class="tarjeta-valor">{{ dashboard.totalExistencias }}</strong>
            <small>unidades registradas</small>
          </article>
          <article class="card tarjeta tarjeta-entrada">
            <span class="tarjeta-icono" aria-hidden="true">EN</span>
            <span class="tarjeta-etiqueta">Entradas</span>
            <strong class="tarjeta-valor">+{{ dashboard.totales.entradas }}</strong>
            <small>netas del periodo</small>
          </article>
          <article class="card tarjeta tarjeta-entrega">
            <span class="tarjeta-icono" aria-hidden="true">SA</span>
            <span class="tarjeta-etiqueta">Entregas</span>
            <strong class="tarjeta-valor">-{{ dashboard.totales.entregas }}</strong>
            <small>netas del periodo</small>
          </article>
          <article class="card tarjeta tarjeta-merma">
            <span class="tarjeta-icono" aria-hidden="true">ME</span>
            <span class="tarjeta-etiqueta">Mermas</span>
            <strong class="tarjeta-valor">-{{ dashboard.totales.mermas }}</strong>
            <small>netas del periodo</small>
          </article>
        </div>
      }

      <div class="inventario-herramientas">
        <label class="busqueda">
          <span class="sr-only">Buscar producto por nombre o SKU</span>
          <span class="busqueda-icono" aria-hidden="true"></span>
          <input type="search" [formControl]="busqueda" placeholder="Buscar por producto o SKU" />
          @if (busqueda.value) {
            <button type="button" aria-label="Limpiar búsqueda" (click)="busqueda.setValue('')">×</button>
          }
        </label>

        <details class="panel-filtros">
          <summary class="btn btn-secundario">Periodo <span aria-hidden="true">⌄</span></summary>
          <div class="panel-filtros-contenido" [formGroup]="filtro">
            <label class="campo"><span>Desde</span><input type="date" formControlName="desde" /></label>
            <label class="campo"><span>Hasta</span><input type="date" formControlName="hasta" /></label>
            <button type="button" class="btn btn-texto" (click)="limpiar()">Todo el historial</button>
            @if (dashboard) {
              <small class="texto-suave">Zona horaria: {{ dashboard.zonaHoraria }}</small>
            }
          </div>
        </details>
      </div>

      <section class="card listado" aria-labelledby="titulo-existencias" [attr.aria-busy]="cargando">
        <div class="listado-cabecera">
          <div>
            <h2 id="titulo-existencias">Existencias por producto</h2>
            @if (dashboard) {
              <p>{{ existenciasFiltradas.length }} de {{ dashboard.existencias.length }} productos</p>
            }
          </div>
          @if (cargando && dashboard) { <span class="cargando-inline" role="status">Actualizando…</span> }
        </div>

        @if (cargando && !dashboard) {
          <div class="lista-skeleton" aria-label="Cargando existencias">
            @for (item of [1, 2, 3]; track item) { <div class="skeleton skeleton-fila"></div> }
          </div>
        } @else if (dashboard && dashboard.existencias.length === 0) {
          <div class="estado-vacio">
            <span class="estado-icono" aria-hidden="true">□</span>
            <p><strong>El inventario todavía está vacío.</strong></p>
            <p>Cargue el inventario inicial mediante una entrada.</p>
          </div>
        } @else if (dashboard && existenciasFiltradas.length === 0) {
          <div class="estado-vacio">
            <span class="estado-icono" aria-hidden="true">?</span>
            <p><strong>No encontramos ese producto.</strong></p>
            <p>Pruebe con otro nombre o SKU.</p>
            <button type="button" class="btn btn-secundario" (click)="busqueda.setValue('')">Limpiar búsqueda</button>
          </div>
        } @else if (dashboard) {
          <div class="tabla-scroll inventario-tabla">
            <table class="tabla">
              <thead><tr><th>Producto</th><th>SKU</th><th>Estado</th><th class="derecha">Existencia</th></tr></thead>
              <tbody>
                @for (item of existenciasFiltradas; track item.productoId) {
                  <tr [class.fila-inactiva]="!item.activo">
                    <td><span class="producto-identidad"><app-category-icon /><strong>{{ item.nombre }}</strong></span></td>
                    <td class="mono">{{ item.sku }}</td>
                    <td><span class="badge" [class.badge-ok]="item.activo" [class.badge-off]="!item.activo"><i aria-hidden="true"></i>{{ item.activo ? 'Activo' : 'Inactivo' }}</span></td>
                    <td class="derecha existencia-celda"><strong>{{ item.existencia }}</strong><span>{{ item.unidad }}</span></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>

          <div class="inventario-cards">
            @for (item of existenciasFiltradas; track item.productoId) {
              <article class="producto-card" [class.fila-inactiva]="!item.activo">
                <app-category-icon />
                <div class="producto-card-info"><strong>{{ item.nombre }}</strong><span class="mono">{{ item.sku }}</span></div>
                <div class="producto-card-stock"><strong>{{ item.existencia }}</strong><span>{{ item.unidad }}</span></div>
              </article>
            }
          </div>
        }
      </section>
    </section>
  `,
})
export class DashboardComponent {
  private readonly fb = inject(FormBuilder);
  readonly formatoLocal = formatoLocal;

  dashboard: Dashboard | null = null;
  error: ErrorApi | null = null;
  cargando = false;

  readonly filtro = this.fb.nonNullable.group({
    desde: [restarDiasLocal(30)],
    hasta: [hoyLocal()],
  });
  readonly busqueda = this.fb.nonNullable.control('');

  private readonly suscripciones = new Subscription();
  private peticion?: Subscription;

  constructor(private readonly api: ApiService) {
    this.suscripciones.add(this.filtro.valueChanges.pipe(debounceTime(150)).subscribe(() => this.cargar()));
    this.cargar();
  }

  get existenciasFiltradas(): ExistenciaProducto[] {
    const termino = this.normalizar(this.busqueda.value.trim());
    if (!termino || !this.dashboard) return this.dashboard?.existencias ?? [];
    return this.dashboard.existencias.filter((item) =>
      this.normalizar(`${item.nombre} ${item.sku}`).includes(termino)
    );
  }

  cargar(): void {
    const { desde, hasta } = this.filtro.getRawValue();
    this.error = null;
    this.cargando = true;
    this.peticion?.unsubscribe();
    this.peticion = this.api.getDashboard(desde || undefined, hasta || undefined).subscribe({
      next: (dashboard) => {
        this.dashboard = dashboard;
        this.cargando = false;
      },
      error: (err: ErrorApi) => {
        this.error = err;
        this.cargando = false;
      },
    });
  }

  limpiar(): void {
    this.filtro.setValue({ desde: '', hasta: '' });
  }

  ngOnDestroy(): void {
    this.suscripciones.unsubscribe();
    this.peticion?.unsubscribe();
  }

  private normalizar(valor: string): string {
    return valor.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();
  }
}
