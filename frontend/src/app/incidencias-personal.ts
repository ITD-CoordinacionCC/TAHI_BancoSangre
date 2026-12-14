import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { BancoSangreApi } from './banco-sangre-api';
import { SesionPersonal, esCuenta } from './sesion-personal';

const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const uidControl = () => new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] });
const texto = () => new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(500)] });
@Component({ selector: 'app-incidencias-personal', imports: [ReactiveFormsModule], templateUrl: './incidencias-personal.html' })
export class IncidenciasPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  protected readonly puedeOperar = computed(() => { const c = this.sesion.estado(); return esCuenta(c) && c.capacidades.includes('operar-inventario'); });
  protected readonly puedeResolver = computed(() => { const c = this.sesion.estado(); return esCuenta(c) && c.capacidades.includes('revision-clinica'); });
  protected readonly procesando = signal(false);
  protected readonly error = signal('');
  protected readonly mensaje = signal('');
  protected readonly incidencia = new FormGroup({ uid: uidControl(), equipo: uidControl(), tipo: new FormControl('TEMPERATURE', { nonNullable: true }),
    descripcion: texto(), unidades: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(3800)] }) });
  protected readonly respaldo = new FormGroup({ incidencia: uidControl(), operacion: uidControl(), resultado: new FormControl('ACTIVE', { nonNullable: true }),
    recuperado: new FormControl('no', { nonNullable: true }), evidencia: texto() });
  protected readonly resolucion = new FormGroup({ incidencia: uidControl(), unidad: uidControl(), operacion: uidControl(),
    disposicion: new FormControl('MANTENER_BLOQUEO', { nonNullable: true }), evidencia: texto() });
  constructor() { this.incidencia.controls.uid.setValue(crypto.randomUUID()); this.respaldo.controls.operacion.setValue(crypto.randomUUID()); this.resolucion.controls.operacion.setValue(crypto.randomUUID()); }
  protected nueva(tipo: 'incidencia' | 'respaldo' | 'resolucion'): void {
    if (this.procesando()) return;
    if (tipo === 'incidencia') this.incidencia.controls.uid.setValue(crypto.randomUUID());
    else this[tipo].controls.operacion.setValue(crypto.randomUUID());
    this.error.set(''); this.mensaje.set('');
  }
  protected guardarIncidencia(): void {
    if (!this.puedeOperar()) return;
    const d = this.incidencia.getRawValue(), unidades = d.unidades.split(/[\s,]+/).filter(Boolean).map(u => u.toLowerCase());
    if (this.incidencia.invalid || !d.descripcion.trim() || unidades.length < 1 || unidades.length > 100 || unidades.some(u => !UID.test(u)) || new Set(unidades).size !== unidades.length) {
      this.incidencia.markAllAsTouched(); this.error.set('Revisa los UID, la descripción y que haya de 1 a 100 unidades distintas.'); return;
    }
    this.ejecutar(csrf => this.api.registrarIncidencia({ uid: d.uid, equipoUid: d.equipo, tipo: d.tipo, descripcion: d.descripcion.trim(), unidades }, csrf), 'Incidencia registrada. Conserva su UID para el seguimiento.');
  }
  protected guardarRespaldo(): void {
    if (!this.puedeOperar()) return;
    const d = this.respaldo.getRawValue();
    if (this.respaldo.invalid || !d.evidencia.trim() || (d.resultado === 'FAILED' && d.recuperado === 'si')) {
      this.respaldo.markAllAsTouched(); this.error.set('Revisa los UID y la evidencia; un respaldo fallido no puede indicar equipo recuperado.'); return;
    }
    this.ejecutar(csrf => this.api.confirmarRespaldo(d.incidencia, { operacionUid: d.operacion, resultado: d.resultado, equipoRecuperado: d.recuperado === 'si', evidencia: d.evidencia.trim() }, csrf), 'Confirmación de respaldo registrada.');
  }
  protected guardarResolucion(): void {
    if (!this.puedeResolver()) return;
    const d = this.resolucion.getRawValue();
    if (this.resolucion.invalid || !d.evidencia.trim()) { this.resolucion.markAllAsTouched(); this.error.set('Revisa los UID y registra la evidencia de la decisión.'); return; }
    this.ejecutar(csrf => this.api.resolverUnidadIncidencia(d.incidencia, d.unidad, { operacionUid: d.operacion, disposicion: d.disposicion, evidencia: d.evidencia.trim() }, csrf), 'Resolución registrada.');
  }
  private ejecutar(crear: (csrf: string) => Observable<void>, mensaje: string): void {
    const c = this.sesion.estado(); if (!esCuenta(c) || this.procesando()) return;
    this.error.set(''); this.mensaje.set(''); this.procesando.set(true);
    crear(c.tokenCsrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: () => { this.procesando.set(false); this.mensaje.set(mensaje); },
      error: (error: unknown) => {
        this.procesando.set(false); const codigo = error instanceof HttpErrorResponse ? error.status : 0;
        if (codigo === 401) { this.sesion.invalidar(); this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.'); }
        else if (codigo === 403) this.error.set('Tu cuenta no tiene permiso para esta operación.');
        else if (codigo === 404) this.error.set('No se encontró la incidencia, el equipo o la unidad.');
        else if (codigo === 409) this.error.set('La operación presenta un conflicto. Revisa la incidencia antes de continuar.');
        else if (codigo === 400) this.error.set('La API rechazó los datos de la operación.');
        else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera e inténtalo de nuevo.');
        else this.error.set('No se pudo confirmar la operación. Conserva el UID y los mismos datos antes de reintentar.');
      },
    });
  }
}
