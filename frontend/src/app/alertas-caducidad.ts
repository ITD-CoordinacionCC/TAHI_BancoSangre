import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { AlertaCaducidad, BancoSangreApi, COMPONENTES } from './banco-sangre-api';
import { SesionPersonal } from './sesion-personal';

@Component({
  selector: 'app-alertas-caducidad',
  imports: [DatePipe, ReactiveFormsModule],
  templateUrl: './alertas-caducidad.html',
})
export class AlertasCaducidad {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  protected readonly formulario = new FormGroup({
    horas: new FormControl<number | null>(24, [Validators.required, Validators.min(1), Validators.max(720), Validators.pattern(/^[0-9]+$/)]),
  });
  protected readonly consultando = signal(false);
  protected readonly alertas = signal<AlertaCaducidad[] | null>(null);
  protected readonly error = signal('');
  protected readonly horizonte = signal(24);

  constructor() { this.consultar(); }

  protected consultar(): void {
    if (this.consultando()) return;
    this.error.set('');
    this.alertas.set(null);
    const horas = this.formulario.controls.horas.value;
    if (this.formulario.invalid || horas === null || !Number.isInteger(horas)) {
      this.formulario.markAllAsTouched();
      this.error.set('Indica un número entero de horas entre 1 y 720.');
      return;
    }
    this.consultando.set(true);
    this.api.alertasCaducidad(horas).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: alertas => {
        this.consultando.set(false);
        this.horizonte.set(horas);
        this.alertas.set(alertas);
      },
      error: (error: unknown) => {
        this.consultando.set(false);
        const estado = error instanceof HttpErrorResponse ? error.status : 0;
        if (estado === 401) {
          this.sesion.invalidar();
          this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.');
        } else if (estado === 403) this.error.set('Tu cuenta no tiene permiso para consultar alertas.');
        else if (estado === 429) this.error.set('Se alcanzó el límite de peticiones. Espera un momento y vuelve a intentarlo.');
        else this.error.set('No se pudieron consultar las alertas. Inténtalo más tarde.');
      },
    });
  }

  protected nombreComponente(codigo: string): string {
    return COMPONENTES.find(componente => componente.codigo === codigo)?.nombre ?? codigo;
  }
}
