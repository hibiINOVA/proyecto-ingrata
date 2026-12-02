import { Component, ElementRef, HostListener, inject, ViewChild } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { debounceTime, Subscription } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { Categoria, ErrorApi, Marca, Producto } from '../../core/models';
import { CategoryIconComponent } from '../../shared/category-icon.component';

@Component({
  selector: 'app-productos',
  standalone: true,
  imports: [ReactiveFormsModule, CategoryIconComponent],
  template: `
    <section class="pagina pagina-productos" aria-labelledby="titulo-productos">
      <header class="pagina-cabecera pagina-cabecera-editorial">
        <div>
          <span class="eyebrow">Catálogo maestro</span>
          <h1 id="titulo-productos">Productos</h1>
          <p>Consulta y administra los artículos del inventario.</p>
        </div>
        @if (auth.puedeGestionarCatalogo) {
          <button #nuevoProducto type="button" class="btn btn-primario" (click)="abrirAlta()">
            <span aria-hidden="true">+</span> Nuevo producto
          </button>
        }
      </header>

      <section class="catalogo-controles" [formGroup]="filtro" aria-label="Filtros de productos">
        <label class="busqueda busqueda-productos">
          <span class="sr-only">Buscar producto por SKU o nombre</span>
          <span class="busqueda-icono" aria-hidden="true"></span>
          <input type="search" formControlName="texto" placeholder="Buscar por nombre o SKU" />
          @if (filtro.controls.texto.value) {
            <button type="button" aria-label="Limpiar búsqueda" (click)="filtro.controls.texto.setValue('')">×</button>
          }
        </label>

        <details class="panel-filtros productos-filtros">
          <summary class="btn btn-secundario">Filtros @if (filtrosActivos) { <span class="filtro-contador">{{ cantidadFiltros }}</span> }</summary>
          <div class="panel-filtros-contenido">
            <label class="campo"><span>Marca</span><select formControlName="marcaId"><option value="">Todas</option>@for (marca of marcas; track marca.id) { <option [value]="marca.id">{{ marca.nombre }}</option> }</select></label>
            <label class="campo"><span>Categoría</span><select formControlName="categoriaId"><option value="">Todas</option>@for (categoria of categorias; track categoria.id) { <option [value]="categoria.id">{{ categoria.nombre }}</option> }</select></label>
            <label class="campo"><span>Estado</span><select formControlName="activo"><option value="">Todos</option><option value="true">Activos</option><option value="false">Inactivos</option></select></label>
            @if (filtrosActivos) { <button type="button" class="btn btn-texto" (click)="limpiarFiltros()">Limpiar filtros</button> }
          </div>
        </details>
        <div class="productos-filtros-desktop">
          <label class="campo"><span>Marca</span><select formControlName="marcaId"><option value="">Todas</option>@for (marca of marcas; track marca.id) { <option [value]="marca.id">{{ marca.nombre }}</option> }</select></label>
          <label class="campo"><span>Categoría</span><select formControlName="categoriaId"><option value="">Todas</option>@for (categoria of categorias; track categoria.id) { <option [value]="categoria.id">{{ categoria.nombre }}</option> }</select></label>
          <label class="campo"><span>Estado</span><select formControlName="activo"><option value="">Todos</option><option value="true">Activos</option><option value="false">Inactivos</option></select></label>
          @if (filtrosActivos) { <button type="button" class="btn btn-texto" (click)="limpiarFiltros()">Limpiar</button> }
        </div>
      </section>

      @if (categorias.length > 0) {
        <div class="chips" aria-label="Filtrar por categoría">
          <button type="button" [class.activo]="!filtro.controls.categoriaId.value" [attr.aria-pressed]="!filtro.controls.categoriaId.value" (click)="filtro.controls.categoriaId.setValue('')">Todas</button>
          @for (categoria of categorias; track categoria.id) {
            <button type="button" [class.activo]="filtro.controls.categoriaId.value === categoria.id.toString()" [attr.aria-pressed]="filtro.controls.categoriaId.value === categoria.id.toString()" (click)="filtro.controls.categoriaId.setValue(categoria.id.toString())">{{ categoria.nombre }}</button>
          }
        </div>
      }

      @if (error) {
        <div class="alerta alerta-error alerta-con-accion" role="alert"><span>{{ error.mensaje }}</span><button type="button" class="btn btn-secundario btn-sm" (click)="cargar()">Reintentar</button></div>
      }

      <section class="card listado catalogo-listado" aria-labelledby="titulo-listado-productos" [attr.aria-busy]="cargando">
        <div class="listado-cabecera">
          <div><h2 id="titulo-listado-productos">Catálogo</h2>@if (!cargando) { <p>{{ productos.length }} {{ productos.length === 1 ? 'producto' : 'productos' }}</p> }</div>
          @if (cargando) { <span class="cargando-inline" role="status">Actualizando…</span> }
        </div>

        @if (cargando && productos.length === 0) {
          <div class="lista-skeleton" aria-label="Cargando productos">@for (item of [1, 2, 3]; track item) { <div class="skeleton skeleton-fila"></div> }</div>
        } @else if (productos.length === 0 && !filtrosActivos) {
          <div class="estado-vacio"><span class="estado-icono" aria-hidden="true">□</span><p><strong>El catálogo todavía está vacío.</strong></p><p>Registre el primer producto para comenzar.</p>@if (auth.puedeGestionarCatalogo) { <button type="button" class="btn btn-primario" (click)="abrirAlta()">Nuevo producto</button> }</div>
        } @else if (productos.length === 0) {
          <div class="estado-vacio"><span class="estado-icono" aria-hidden="true">?</span><p><strong>No encontramos productos.</strong></p><p>Pruebe con otra búsqueda o ajuste los filtros.</p><button type="button" class="btn btn-secundario" (click)="limpiarFiltros(true)">Limpiar búsqueda y filtros</button></div>
        } @else {
          <div class="tabla-scroll productos-tabla">
            <table class="tabla">
              <thead><tr><th>Producto</th><th>SKU</th><th>Código de barras</th><th>Marca</th><th class="derecha">Existencia</th><th>Estado</th>@if (auth.puedeGestionarCatalogo) { <th><span class="sr-only">Acciones</span></th> }</tr></thead>
              <tbody>
                @for (producto of productos; track producto.id) {
                  <tr [class.fila-inactiva]="!producto.activo">
                    <td><span class="producto-identidad"><app-category-icon [category]="producto.categoria" /><span><strong>{{ producto.nombre }}</strong><small>{{ producto.categoria }} · {{ producto.unidad }}</small></span></span></td>
                    <td class="mono">{{ producto.sku }}</td>
                    <td class="mono">{{ producto.codigoBarras || 'Sin código' }}</td>
                    <td>{{ producto.marca }}</td>
                    <td class="derecha existencia-celda"><strong>{{ producto.existencia }}</strong><span>{{ producto.unidad }}</span></td>
                    <td><span class="badge" [class.badge-ok]="producto.activo" [class.badge-off]="!producto.activo"><i aria-hidden="true"></i>{{ producto.activo ? 'Activo' : 'Inactivo' }}</span></td>
                    @if (auth.puedeGestionarCatalogo) {
                      <td class="acciones-fila"><button type="button" class="btn btn-secundario btn-sm" (click)="abrirEdicion(producto)">Editar</button><button type="button" class="btn btn-peligro btn-sm" (click)="cambiarEstado(producto)">{{ producto.activo ? 'Desactivar' : 'Activar' }}</button></td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>

          <div class="productos-cards">
            @for (producto of productos; track producto.id) {
              <details class="producto-card producto-card-detalle" [class.fila-inactiva]="!producto.activo">
                <summary>
                  <app-category-icon [category]="producto.categoria" />
                  <span class="producto-card-info"><small>{{ producto.categoria }}</small><strong>{{ producto.nombre }}</strong><span>{{ producto.marca }} · {{ producto.unidad }}</span></span>
                  <span class="producto-card-stock"><strong>{{ producto.existencia }}</strong><span>{{ producto.unidad }}</span></span>
                </summary>
                <div class="producto-card-meta">
                  <span><small>SKU</small><strong class="mono">{{ producto.sku }}</strong></span>
                  <span><small>Código de barras</small><strong class="mono">{{ producto.codigoBarras || 'Sin código' }}</strong></span>
                  <span><small>Estado</small><strong>{{ producto.activo ? 'Activo' : 'Inactivo' }}</strong></span>
                </div>
                @if (auth.puedeGestionarCatalogo) {
                  <div class="acciones"><button type="button" class="btn btn-secundario" (click)="abrirEdicion(producto)">Editar</button><button type="button" class="btn btn-peligro" (click)="cambiarEstado(producto)">{{ producto.activo ? 'Desactivar' : 'Activar' }}</button></div>
                }
              </details>
            }
          </div>
        }
      </section>

      @if (formulario.visible) {
        <div class="panel-backdrop" (click)="cerrarFormulario()">
          <section class="producto-drawer" role="dialog" aria-modal="true" [attr.aria-labelledby]="formulario.id ? 'titulo-editar-producto' : 'titulo-nuevo-producto'" (click)="$event.stopPropagation()">
            <header><div><span class="eyebrow">Catálogo</span><h2 [id]="formulario.id ? 'titulo-editar-producto' : 'titulo-nuevo-producto'">{{ formulario.id ? 'Editar producto' : 'Nuevo producto' }}</h2></div><button type="button" class="btn-icon" aria-label="Cerrar formulario" (click)="cerrarFormulario()">×</button></header>
            <form [formGroup]="form" (ngSubmit)="guardar()" class="drawer-form">
              <div class="drawer-form-cuerpo">
                <label class="campo"><span>Nombre *</span><input #primerCampo type="text" formControlName="nombre" maxlength="120" [attr.aria-invalid]="!!campoError('nombre')" />@if (campoError('nombre')) { <small class="error">{{ campoError('nombre') }}</small> }</label>
                <label class="campo"><span>SKU *</span><input type="text" formControlName="sku" maxlength="40" class="mono" [attr.aria-invalid]="!!campoError('sku')" />@if (campoError('sku')) { <small class="error">{{ campoError('sku') }}</small> }</label>
                <label class="campo"><span>Código de barras</span><input type="text" formControlName="codigoBarras" maxlength="50" class="mono" placeholder="Opcional" /><small class="ayuda">Identificador para el lector, diferente del SKU.</small></label>
                <label class="campo"><span>Marca *</span><select formControlName="marcaId" [attr.aria-invalid]="!!campoError('marcaId')"><option value="">Seleccione…</option>@for (marca of marcasActivas; track marca.id) { <option [value]="marca.id">{{ marca.nombre }}</option> }</select>@if (campoError('marcaId')) { <small class="error">{{ campoError('marcaId') }}</small> }</label>
                <label class="campo"><span>Categoría *</span><select formControlName="categoriaId" [attr.aria-invalid]="!!campoError('categoriaId')"><option value="">Seleccione…</option>@for (categoria of categoriasActivas; track categoria.id) { <option [value]="categoria.id">{{ categoria.nombre }}</option> }</select>@if (campoError('categoriaId')) { <small class="error">{{ campoError('categoriaId') }}</small> }</label>
                <label class="campo"><span>Unidad o presentación *</span><input type="text" formControlName="unidad" maxlength="20" placeholder="botella, pieza, caja…" [attr.aria-invalid]="!!campoError('unidad')" />@if (campoError('unidad')) { <small class="error">{{ campoError('unidad') }}</small> }@if (formulario.id) { <small class="ayuda">No puede cambiarse si el producto tiene movimientos.</small> }</label>
                @if (errorForm) { <div class="alerta alerta-error" role="alert">{{ errorForm.mensaje }}</div> }
              </div>
              <footer><button type="button" class="btn btn-secundario" (click)="cerrarFormulario()">Cancelar</button><button type="submit" class="btn btn-primario" [disabled]="ocupado">{{ ocupado ? 'Guardando…' : 'Guardar producto' }}</button></footer>
            </form>
          </section>
        </div>
      }
    </section>
  `,
})
export class ProductosComponent {
  private readonly fb = inject(FormBuilder);

  productos: Producto[] = [];
  marcas: Marca[] = [];
  categorias: Categoria[] = [];
  cargando = false;
  ocupado = false;
  error: ErrorApi | null = null;
  errorForm: ErrorApi | null = null;

  @ViewChild('primerCampo') private primerCampo?: ElementRef<HTMLInputElement>;
  @ViewChild('nuevoProducto') private botonNuevo?: ElementRef<HTMLButtonElement>;

  readonly filtro = this.fb.nonNullable.group({
    texto: [''],
    marcaId: [''],
    categoriaId: [''],
    activo: [''],
  });

  readonly form = this.fb.nonNullable.group({
    sku: ['', Validators.required],
    codigoBarras: [''],
    nombre: ['', Validators.required],
    marcaId: ['', Validators.required],
    categoriaId: ['', Validators.required],
    unidad: ['', Validators.required],
  });

  formulario: { visible: boolean; id: number | null } = { visible: false, id: null };

  private readonly suscripciones = new Subscription();
  private peticion?: Subscription;

  constructor(
    private readonly api: ApiService,
    readonly auth: AuthService
  ) {
    this.suscripciones.add(this.filtro.valueChanges.pipe(debounceTime(250)).subscribe(() => this.cargar()));
  }

  get marcasActivas(): Marca[] {
    return this.marcas.filter((m) => m.activo);
  }

  get categoriasActivas(): Categoria[] {
    return this.categorias.filter((c) => c.activo);
  }

  get filtrosActivos(): boolean {
    const { texto, marcaId, categoriaId, activo } = this.filtro.getRawValue();
    return !!(texto.trim() || marcaId || categoriaId || activo);
  }

  get cantidadFiltros(): number {
    const { marcaId, categoriaId, activo } = this.filtro.getRawValue();
    return [marcaId, categoriaId, activo].filter(Boolean).length;
  }

  ngOnInit(): void {
    this.suscripciones.add(this.api.getMarcas().subscribe({ next: (marcas) => (this.marcas = marcas), error: (err: ErrorApi) => (this.error = err) }));
    this.suscripciones.add(this.api.getCategorias().subscribe({ next: (categorias) => (this.categorias = categorias), error: (err: ErrorApi) => (this.error = err) }));
    this.cargar();
  }

  ngOnDestroy(): void {
    this.suscripciones.unsubscribe();
    this.peticion?.unsubscribe();
  }

  cargar(): void {
    const { texto, marcaId, categoriaId, activo } = this.filtro.getRawValue();
    this.cargando = true;
    this.error = null;
    this.peticion?.unsubscribe();
    this.peticion = this.api
      .getProductos({
        texto: texto.trim() || undefined,
        marcaId: marcaId ? Number(marcaId) : undefined,
        categoriaId: categoriaId ? Number(categoriaId) : undefined,
        activo: activo === '' ? undefined : activo === 'true',
      })
      .subscribe({
        next: (respuesta) => {
          this.productos = respuesta.elementos;
          this.cargando = false;
        },
        error: (err: ErrorApi) => {
          this.error = err;
          this.cargando = false;
        },
      });
  }

  abrirAlta(): void {
    this.formulario = { visible: true, id: null };
    this.errorForm = null;
    this.form.reset({
      sku: '',
      codigoBarras: '',
      nombre: '',
      marcaId: '',
      categoriaId: '',
      unidad: '',
    });
    setTimeout(() => this.primerCampo?.nativeElement.focus());
  }

  abrirEdicion(producto: Producto): void {
    this.formulario = { visible: true, id: producto.id };
    this.errorForm = null;
    this.form.setValue({
      sku: producto.sku,
      codigoBarras: producto.codigoBarras ?? '',
      nombre: producto.nombre,
      marcaId: String(producto.marcaId),
      categoriaId: String(producto.categoriaId),
      unidad: producto.unidad,
    });
    setTimeout(() => this.primerCampo?.nativeElement.focus());
  }

  cerrarFormulario(): void {
    const devolverFoco = this.formulario.id === null;
    this.formulario = { visible: false, id: null };
    this.errorForm = null;
    if (devolverFoco) queueMicrotask(() => this.botonNuevo?.nativeElement.focus());
  }

  @HostListener('document:keydown.escape')
  cerrarConEscape(): void {
    if (this.formulario.visible && !this.ocupado) this.cerrarFormulario();
  }

  limpiarFiltros(incluirTexto = false): void {
    this.filtro.setValue({
      texto: incluirTexto ? '' : this.filtro.controls.texto.value,
      marcaId: '',
      categoriaId: '',
      activo: '',
    });
  }

  campoError(campo: string): string | null {
    const control = this.form.get(campo);
    if (!control || !control.invalid || !(control.dirty || control.touched)) {
      return null;
    }
    if (control.errors?.['required']) {
      return 'Este campo es obligatorio.';
    }
    return 'Valor no válido.';
  }

  guardar(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const valor = this.form.getRawValue();
    const cuerpo: Partial<Producto> = {
      sku: valor.sku.trim(),
      codigoBarras: valor.codigoBarras.trim() || null,
      nombre: valor.nombre.trim(),
      marcaId: Number(valor.marcaId),
      categoriaId: Number(valor.categoriaId),
      unidad: valor.unidad.trim(),
    };

    this.ocupado = true;
    this.errorForm = null;

    const peticion = this.formulario.id
      ? this.api.editarProducto(this.formulario.id, cuerpo)
      : this.api.crearProducto(cuerpo);

    peticion.subscribe({
      next: () => {
        this.ocupado = false;
        this.cerrarFormulario();
        this.cargar();
      },
      error: (err: ErrorApi) => {
        // Los datos capturados se conservan ante un error (IU-02)
        this.ocupado = false;
        this.errorForm = err;
      },
    });
  }

  cambiarEstado(producto: Producto): void {
    this.api.estadoProducto(producto.id, !producto.activo).subscribe({
      next: () => this.cargar(),
      error: (err: ErrorApi) => (this.error = err),
    });
  }
}
