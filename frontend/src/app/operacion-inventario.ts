import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { BancoSangreApi, ConciliacionInventario } from './banco-sangre-api';
import { SesionPersonal, esCuenta } from './sesion-personal';

const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const uidControl = () => new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] });
const motivoControl = () => new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(500)] });

@Component({ selector: 'app-operacion-inventario', imports: [ReactiveFormsModule], templateUrl: './operacion-inventario.html' })
export class OperacionInventario {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  protected readonly procesando = signal(false);
  protected readonly error = signal('');
  protected readonly mensaje = signal('');
  protected readonly conciliacion = signal<ConciliacionInventario | null>(null);
  protected readonly traslado = new FormGroup({ unidad: uidControl(), origen: uidControl(), destino: uidControl(), operacion: uidControl(), motivo: motivoControl() });
  protected readonly baja = new FormGroup({ unidad: uidControl(), operacion: uidControl(), motivo: motivoControl(),
    destino: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(120)] }) });
  protected readonly conteo = new FormGroup({ ubicacion: uidControl(), operacion: uidControl(),
    unidades: new FormControl('', { nonNullable: true, validators: Validators.maxLength(19000) }), motivo: motivoControl() });

  constructor() {
    this.traslado.controls.operacion.setValue(crypto.randomUUID());
    this.baja.controls.operacion.setValue(crypto.randomUUID());
    this.conteo.controls.operacion.setValue(crypto.randomUUID());
  }
  protected nuevo(tipo: 'traslado' | 'baja' | 'conteo'): void {
    if (this.procesando()) return;
    this[tipo].controls.operacion.setValue(crypto.randomUUID());
    this.error.set(''); this.mensaje.set(''); this.conciliacion.set(null);
  }
  protected guardarTraslado(): void {
    const d = this.traslado.getRawValue();
    if (this.traslado.invalid || !d.motivo.trim() || d.origen.toLowerCase() === d.destino.toLowerCase()) {
      this.traslado.markAllAsTouched(); this.error.set('Revisa los UID, el motivo y que origen y destino sean diferentes.'); return;
    }
    this.ejecutar(csrf => this.api.trasladarUnidad(d.unidad, { origenUid: d.origen, destinoUid: d.destino, operacionUid: d.operacion, motivo: d.motivo.trim() }, csrf), 'Traslado registrado.');
  }
  protected guardarBaja(): void {
    const d = this.baja.getRawValue();
    if (this.baja.invalid || !d.motivo.trim() || !d.destino.trim()) {
      this.baja.markAllAsTouched(); this.error.set('Revisa los UID, el motivo y el destino de la baja.'); return;
    }
    this.ejecutar(csrf => this.api.darBajaUnidad(d.unidad, { operacionUid: d.operacion, motivo: d.motivo.trim(), destino: d.destino.trim() }, csrf), 'Baja registrada.');
  }
  protected guardarConteo(): void {
    const d = this.conteo.getRawValue();
    const unidades = d.unidades.split(/[\s,]+/).filter(Boolean).map(u => u.toLowerCase());
    if (this.conteo.invalid || !d.motivo.trim() || unidades.length > 500 || unidades.some(u => !UID.test(u)) || new Set(unidades).size !== unidades.length) {
      this.conteo.markAllAsTouched(); this.error.set('Revisa los UID, el motivo y que las unidades sean válidas y no se repitan.'); return;
    }
    this.ejecutar(csrf => this.api.conciliarUbicacion(d.ubicacion, { operacionUid: d.operacion, unidadesObservadas: unidades, motivo: d.motivo.trim() }, csrf),
      'Conciliación registrada.', resultado => this.conciliacion.set(resultado));
  }
  private ejecutar<T>(crear: (csrf: string) => Observable<T>, mensaje: string, recibir?: (resultado: T) => void): void {
    const cuenta = this.sesion.estado();
    if (!esCuenta(cuenta) || !cuenta.capacidades.includes('operar-inventario') || this.procesando()) return;
    this.error.set(''); this.mensaje.set(''); this.conciliacion.set(null); this.procesando.set(true);
    crear(cuenta.tokenCsrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: resultado => { this.procesando.set(false); recibir?.(resultado); this.mensaje.set(mensaje); },
      error: (error: unknown) => {
        this.procesando.set(false);
        const codigo = error instanceof HttpErrorResponse ? error.status : 0;
        if (codigo === 401) { this.sesion.invalidar(); this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.'); }
        else if (codigo === 403) this.error.set('Tu cuenta no tiene permiso para esta operación.');
        else if (codigo === 404) this.error.set('No se encontró la unidad o la ubicación.');
        else if (codigo === 409) this.error.set('La operación presenta un conflicto. Revisa el estado de la unidad y consulta al responsable.');
        else if (codigo === 400) this.error.set('La API rechazó los datos de la operación.');
        else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera un momento e inténtalo de nuevo.');
        else this.error.set('No se pudo confirmar la operación. Conserva el UID y los mismos datos antes de reintentar.');
      },
    });
  }
}
