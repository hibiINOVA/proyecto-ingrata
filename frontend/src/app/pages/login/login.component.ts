import { Component, inject } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { ErrorApi } from '../../core/models';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [ReactiveFormsModule],
  template: `
    <div class="login-contenedor">
      <form class="card login-tarjeta" [formGroup]="formulario" (ngSubmit)="enviar()">
        <div class="login-arte" aria-hidden="true">
          <span class="login-forma login-forma-uno"></span>
          <span class="login-forma login-forma-dos"></span>
          <span class="login-forma login-forma-tres"></span>
          <span class="login-forma login-forma-cuatro"></span>
        </div>

        <section class="login-formulario" aria-labelledby="login-titulo">
          <header class="login-identidad">
            <span class="login-icono" aria-hidden="true">
              <svg viewBox="0 0 24 24" focusable="false">
                <path d="m12 2 9 4.5v11L12 22l-9-4.5v-11L12 2Zm0 2.2L6.4 7 12 9.8 17.6 7 12 4.2ZM5 8.6v7.7l6 3v-7.7l-6-3Zm8 10.7 6-3V8.6l-6 3v7.7Z" />
              </svg>
            </span>
            <h1 id="login-titulo">Inventario Ingrata</h1>
          </header>

          <label class="campo">
            <span>Identificador *</span>
            <input type="text" formControlName="identificador" autocomplete="username" placeholder="Tu usuario" />
            @if (mostrarError('identificador')) {
              <small class="error">El identificador es obligatorio.</small>
            }
          </label>

          <label class="campo">
            <span>Contraseña *</span>
            <input type="password" formControlName="password" autocomplete="current-password" placeholder="Tu contraseña" />
            @if (mostrarError('password')) {
              <small class="error">La contraseña es obligatoria.</small>
            }
          </label>

          @if (error) {
            <div class="alerta alerta-error" role="alert">{{ error.mensaje }}</div>
          }

          <button type="submit" class="btn btn-primario btn-block" [disabled]="ocupado">
            {{ ocupado ? 'Ingresando…' : 'Ingresar' }}
          </button>

          <button type="button" class="btn btn-secundario btn-block" (click)="rellenarDemo()" [disabled]="ocupado">
            Acceso Demo Rápido
          </button>
          <small class="demo-nota">Demo: usa BOOTSTRAP_ADMIN_ID / BOOTSTRAP_ADMIN_PASSWORD del backend.</small>
        </section>
      </form>
    </div>
  `,
})
export class LoginComponent {
  private readonly fb = inject(FormBuilder);

  readonly formulario = this.fb.nonNullable.group({
    identificador: ['', Validators.required],
    password: ['', Validators.required],
  });
  ocupado = false;
  error: ErrorApi | null = null;

  constructor(
    private readonly auth: AuthService,
    private readonly router: Router
  ) {}

  mostrarError(campo: string): boolean {
    const control = this.formulario.get(campo);
    return !!control && control.invalid && (control.dirty || control.touched);
  }

  enviar(): void {
    if (this.formulario.invalid) {
      this.formulario.markAllAsTouched();
      return;
    }

    this.ocupado = true;
    this.error = null;

    const { identificador, password } = this.formulario.getRawValue();
    this.auth.login(identificador.trim(), password).subscribe({
      next: () => {
        this.ocupado = false;
        this.router.navigate(['/dashboard']);
      },
      error: (err: ErrorApi) => {
        this.ocupado = false;
        this.error = err;
      },
    });
  }

  rellenarDemo(): void {
    this.formulario.setValue({ identificador: 'admin', password: 'DemoAdmin.123' });
  }
}
