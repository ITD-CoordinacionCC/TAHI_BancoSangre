import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { BancoSangreApi, COMPONENTES, ConsumoModulo, DemandaComponente } from './banco-sangre-api';
import { SesionPersonal } from './sesion-personal';

@Component({ selector: 'app-reportes-personal', imports: [ReactiveFormsModule], templateUrl: './reportes-personal.html' })
export class ReportesPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  protected readonly formulario = new FormGroup({
    desde: new FormControl('', { nonNullable: true, validators: Validators.required }),
    hasta: new FormControl('', { nonNullable: true, validators: Validators.required }),
  });
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly resultado = signal<{ demanda: DemandaComponente[]; consumo: ConsumoModulo[]; donadores: { donadoresUnicos: number; evaluaciones: number; donaciones: number } } | null>(null);
  protected consultar(): void {
    if (this.cargando()) return;
    this.error.set(''); this.resultado.set(null);
    const datos = this.formulario.getRawValue();
    const desde = new Date(datos.desde), hasta = new Date(datos.hasta);
    if (this.formulario.invalid || !Number.isFinite(desde.getTime()) || !Number.isFinite(hasta.getTime()) || hasta <= desde) {
      this.formulario.markAllAsTouched(); this.error.set('Indica un inicio y un fin válidos; el fin debe ser posterior al inicio.'); return;
    }
    this.cargando.set(true);
    forkJoin({ demanda: this.api.reporteDemanda(desde.toISOString(), hasta.toISOString()),
      consumo: this.api.reporteConsumo(desde.toISOString(), hasta.toISOString()),
      donadores: this.api.reporteDonadores(desde.toISOString(), hasta.toISOString()) }).pipe(takeUntilDestroyed(this.vida)).subscribe({
        next: datos => { this.cargando.set(false); this.resultado.set(datos); },
        error: (error: unknown) => {
          this.cargando.set(false);
          const codigo = error instanceof HttpErrorResponse ? error.status : 0;
          if (codigo === 401) { this.sesion.invalidar(); this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.'); }
          else if (codigo === 403) this.error.set('Tu cuenta no tiene permiso para consultar reportes.');
          else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera un momento y vuelve a intentarlo.');
          else this.error.set('No se pudieron consultar los reportes. Inténtalo más tarde.');
        },
      });
  }
  protected nombreComponente(codigo: string): string { return COMPONENTES.find(c => c.codigo === codigo)?.nombre ?? codigo; }
}
