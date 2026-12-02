import { Component, inject } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { AuthService } from '../../core/auth.service';
import { ErrorApi } from '../../core/models';

@Component({
  selector: 'app-perfil',
  standalone: true,
  imports: [ReactiveFormsModule],
  template: `
    <div class="pagina-cabecera">
      <h1>Mi perfil</h1>
    </div>

    <div class="card">
      <section class="perfil-datos">
        <h2>Datos de la cuenta</h2>
        <dl class="lista-datos">
          <div class="fila-dato">
            <dt>Identificador</dt>
            <dd>{{ auth.usuario?.identificador }}</dd>
          </div>
          <div class="fila-dato">
            <dt>Nombre completo</dt>
            <dd>{{ auth.usuario?.nombreCompleto }}</dd>
          </div>
          <div class="fila-dato">
            <dt>Rol</dt>
            <dd>{{ auth.usuario?.rol }}</dd>
          </div>
        </dl>
      </section>

      <section class="perfil-contrasena">
        <h2>Cambiar contraseña</h2>
        <form [formGroup]="formulario" (ngSubmit)="enviar()">
          <label class="campo">
            <span>Contraseña actual *</span>
            <input type="password" formControlName="contrasenaActual" autocomplete="current-password" />
            @if (mostrarError('contrasenaActual')) {
              <small class="error">La contraseña actual es obligatoria.</small>
            }
          </label>

          <label class="campo">
            <span>Nueva contraseña *</span>
            <input type="password" formControlName="nuevaContrasena" autocomplete="new-password" />
            @if (mostrarError('nuevaContrasena')) {
              <small class="error">La contraseña debe tener al menos 8 caracteres.</small>
            }
          </label>

          @if (error) {
            <div class="alerta alerta-error" role="alert">{{ error.mensaje }}</div>
          }

          <button type="submit" class="btn btn-primario" [disabled]="ocupado">
            {{ ocupado ? 'Guardando…' : 'Cambiar contraseña' }}
          </button>
        </form>
      </section>
    </div>
  `,
})
export class PerfilComponent {
  private readonly fb = inject(FormBuilder);
  readonly auth = inject(AuthService);

  readonly formulario = this.fb.nonNullable.group({
    contrasenaActual: ['', Validators.required],
    nuevaContrasena: ['', [Validators.required, Validators.minLength(8)]],
  });

  ocupado = false;
  error: ErrorApi | null = null;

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

    const { contrasenaActual, nuevaContrasena } = this.formulario.getRawValue();

    this.auth.cambiarContrasena(contrasenaActual, nuevaContrasena).subscribe({
      next: () => {
        this.ocupado = false;
        this.formulario.reset();
      },
      error: (err: ErrorApi) => {
        this.ocupado = false;
        this.error = err;
      },
    });
  }
}
