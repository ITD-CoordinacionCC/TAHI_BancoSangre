import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { BancoSangreApi, TrazabilidadUnidad as Detalle } from './banco-sangre-api';
import { SesionPersonal } from './sesion-personal';

const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

@Component({ selector: 'app-trazabilidad-unidad', imports: [DatePipe, ReactiveFormsModule], templateUrl: './trazabilidad-unidad.html' })
export class TrazabilidadUnidad {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  protected readonly formulario = new FormGroup({ uid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }) });
  protected readonly consultando = signal(false);
  protected readonly detalle = signal<Detalle | null>(null);
  protected readonly error = signal('');

  protected consultar(): void {
    if (this.consultando()) return;
    const campo = this.formulario.controls.uid;
    campo.setValue(campo.value.trim());
    this.error.set('');
    this.detalle.set(null);
    if (this.formulario.invalid) {
      campo.markAsTouched();
      this.error.set('Escribe un UID de unidad válido.');
      return;
    }
    this.consultando.set(true);
    this.api.trazabilidadUnidad(campo.value).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: detalle => { this.consultando.set(false); this.detalle.set(detalle); },
      error: (error: unknown) => {
        this.consultando.set(false);
        const codigo = error instanceof HttpErrorResponse ? error.status : 0;
        if (codigo === 401) { this.sesion.invalidar(); this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.'); }
        else if (codigo === 403) this.error.set('Tu cuenta no tiene permiso para consultar la trazabilidad.');
        else if (codigo === 404) this.error.set('No se encontró la unidad.');
        else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera un momento y vuelve a intentarlo.');
        else this.error.set('No se pudo consultar la trazabilidad. Inténtalo más tarde.');
      },
    });
  }
}
