import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { BancoSangreApi } from './banco-sangre-api';
import { SesionPersonal } from './sesion-personal';

type Resultado =
  | { tipo: 'existencia'; clave: string; cantidad: number; unidad: string | null }
  | { tipo: 'sin-coincidencias'; clave: string };

@Component({
  selector: 'app-almacen-personal',
  imports: [ReactiveFormsModule],
  templateUrl: './almacen-personal.html',
})
export class AlmacenPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  protected readonly clave = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.maxLength(30), Validators.pattern(/^[A-Za-z0-9_-]+$/)],
  });
  protected readonly formulario = new FormGroup({ clave: this.clave });
  protected readonly consultando = signal(false);
  protected readonly resultado = signal<Resultado | null>(null);
  protected readonly error = signal('');

  protected consultar(): void {
    if (this.consultando()) return;
    const clave = this.clave.value.trim();
    this.clave.setValue(clave);
    this.resultado.set(null);
    this.error.set('');
    if (this.clave.invalid) {
      this.clave.markAsTouched();
      this.error.set('Escribe una clave de hasta 30 caracteres con letras, números, guion o guion bajo.');
      return;
    }
    this.consultando.set(true);
    this.api.consultarInsumo(clave).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => {
        this.consultando.set(false);
        if (respuesta?.estado === 'sinCoincidencias' || respuesta?.estado === 2) {
          this.resultado.set({ tipo: 'sin-coincidencias', clave });
        } else if ((respuesta?.estado === 0 || respuesta?.estado === 'confirmada') &&
            typeof respuesta.disponibles === 'number' && Number.isFinite(respuesta.disponibles) && respuesta.disponibles >= 0) {
          this.resultado.set({ tipo: 'existencia', clave, cantidad: respuesta.disponibles, unidad: respuesta.unidadMedida ?? null });
        } else {
          this.error.set('La respuesta de Almacén no contiene una existencia válida.');
        }
      },
      error: (error: unknown) => {
        this.consultando.set(false);
        const estado = error instanceof HttpErrorResponse ? error.status : 0;
        if (estado === 401) {
          this.sesion.invalidar();
          this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.');
        } else if (estado === 403) {
          this.error.set('Tu cuenta no tiene permiso para consultar Almacén.');
        } else if (estado === 404) {
          this.error.set('No se encontró el insumo o la consulta aún no está habilitada.');
        } else if (estado === 429) {
          this.error.set('Se alcanzó el límite de peticiones. Espera un momento y vuelve a intentarlo.');
        } else {
          this.error.set('No se pudo consultar Almacén. Inténtalo más tarde.');
        }
      },
    });
  }
}
