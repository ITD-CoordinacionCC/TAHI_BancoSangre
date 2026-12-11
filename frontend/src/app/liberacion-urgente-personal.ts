import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BancoSangreApi, LiberacionUrgente } from './banco-sangre-api';
import { EstadoOperacionPersonal, UID } from './estado-operacion-personal';

@Component({ selector: 'app-liberacion-urgente-personal', imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './liberacion-urgente-personal.html', providers: [EstadoOperacionPersonal] })
export class LiberacionUrgentePersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly vida = inject(DestroyRef);
  protected readonly operacion = inject(EstadoOperacionPersonal);
  protected readonly detalle = signal<LiberacionUrgente | null>(null);
  protected readonly consulta = new FormControl('', { nonNullable: true });
  protected readonly solicitud = new FormGroup({
    folio: new FormControl('', { nonNullable: true, validators: Validators.maxLength(80) }),
    motivo: new FormControl('', { nonNullable: true, validators: Validators.maxLength(500) }),
    unidades: new FormControl('', { nonNullable: true, validators: Validators.maxLength(1900) }),
  });
  private pendiente: { contenido: string; uid: string } | null = null;

  constructor() {
    const parametros = inject(ActivatedRoute).snapshot.queryParamMap;
    this.solicitud.patchValue({ folio: parametros.get('folio')?.slice(0, 80) ?? '', unidades: parametros.get('unidad')?.slice(0, 36) ?? '' });
  }

  protected solicitar(): void {
    const csrf = this.operacion.csrf('solicitar-liberacion-urgente');
    if (!csrf) return;
    const datos = this.solicitud.getRawValue();
    const folio = datos.folio.trim().toUpperCase();
    const motivo = datos.motivo.trim();
    const unidades = datos.unidades.toLowerCase().split(/[\s,]+/).filter(Boolean).sort();
    if (this.solicitud.invalid || !/^SOL-(?!0{32}$)[0-9A-F]{32}$/.test(folio) || !motivo || unidades.length < 1 || unidades.length > 50 ||
        unidades.some(uid => !UID.test(uid)) || new Set(unidades).size !== unidades.length) {
      this.operacion.rechazar('Indica un folio urgente, el motivo y entre 1 y 50 unidades distintas.'); return;
    }
    const contenido = JSON.stringify([folio, motivo, unidades]);
    if (this.pendiente && this.pendiente.contenido !== contenido) {
      this.operacion.rechazar('Hay una solicitud sin confirmar. Consulta el UID de operación antes de cambiar los datos.'); return;
    }
    const operacionUid = this.pendiente?.uid ?? crypto.randomUUID();
    this.pendiente = { contenido, uid: operacionUid };
    this.consulta.setValue(operacionUid);
    this.detalle.set(null);
    this.operacion.iniciar();
    this.api.solicitarLiberacionUrgente(folio, { operacionUid, motivo, unidades }, csrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => {
        if (!this.confirmar(operacionUid, respuesta, 'Solicitud de liberación registrada.')) return;
        this.pendiente = null;
        this.solicitud.reset();
      },
      error: error => {
        this.operacion.fallar(error);
        if (this.operacion.errorDefinitivo(error)) this.pendiente = null;
      },
    });
  }

  protected consultar(): void {
    if (this.operacion.procesando() || (!this.operacion.puede('solicitar-liberacion-urgente') && !this.operacion.puede('autorizar-liberacion-urgente'))) return;
    const uid = this.consulta.value.trim();
    this.detalle.set(null);
    if (!UID.test(uid)) { this.operacion.rechazar('Indica un UID de liberación válido.'); return; }
    this.operacion.iniciar();
    this.api.consultarLiberacionUrgente(uid).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => {
        if (this.confirmar(uid, respuesta, '') && this.pendiente?.uid === respuesta.uid) this.pendiente = null;
      },
      error: error => this.operacion.fallar(error),
    });
  }

  protected autorizar(): void {
    const csrf = this.operacion.csrf('autorizar-liberacion-urgente');
    const actual = this.detalle();
    if (!csrf || actual?.estado !== 'pendiente_autorizacion') return;
    this.operacion.iniciar();
    this.api.autorizarLiberacionUrgente(actual.uid, csrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => {
        if (respuesta?.estado !== 'despachada' || !respuesta.folioEntrega) {
          this.operacion.terminar(); this.operacion.rechazar('No se confirmó el despacho. Consulta de nuevo la liberación.'); return;
        }
        this.confirmar(actual.uid, respuesta, 'Despacho autorizado.');
      },
      error: error => this.operacion.fallar(error),
    });
  }

  private confirmar(uid: string, respuesta: LiberacionUrgente, mensaje: string): boolean {
    if (respuesta?.uid?.toLowerCase() !== uid.toLowerCase() || !Array.isArray(respuesta.unidades)) {
      this.operacion.terminar(); this.operacion.rechazar('La respuesta no confirma esta liberación.'); return false;
    }
    this.detalle.set(respuesta);
    this.operacion.terminar(mensaje);
    return true;
  }
}
