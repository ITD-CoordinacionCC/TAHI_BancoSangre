import { Component, DestroyRef, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { BancoSangreApi, COMPONENTES } from './banco-sangre-api';
import { EstadoOperacionPersonal, UID } from './estado-operacion-personal';

const identificador = () => new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] });
const codigo = (maximo: number) => new FormControl('', {
  nonNullable: true, validators: [Validators.required, Validators.maxLength(maximo), Validators.pattern(/^[A-Za-z0-9_-]+$/)],
});

@Component({ selector: 'app-procesamiento-personal', imports: [ReactiveFormsModule], templateUrl: './procesamiento-personal.html',
  providers: [EstadoOperacionPersonal] })
export class ProcesamientoPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly vida = inject(DestroyRef);
  protected readonly operacion = inject(EstadoOperacionPersonal);
  protected readonly componentes = COMPONENTES;
  protected readonly unidad = new FormGroup({
    origen: new FormControl<'donacion' | 'unidad'>('donacion', { nonNullable: true }), origenUid: identificador(),
    numero: codigo(60), componente: codigo(40), variante: codigo(60), versionPolitica: codigo(30),
    ubicacionUid: identificador(), caducidad: new FormControl('', { nonNullable: true, validators: Validators.required }),
  });
  protected readonly bloqueo = new FormGroup({ uid: identificador(), codigo: codigo(40),
    motivo: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(500)] }) });
  protected readonly revision = new FormGroup({
    unidad: identificador(), resultadoAboUid: identificador(), resultadoRhUid: identificador(),
    validaHasta: new FormControl('', { nonNullable: true, validators: Validators.required }),
    referencia: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(200)] }),
  });
  private revisionPendiente: { contenido: string; uid: string } | null = null;
  protected readonly liberacion = new FormGroup({ uid: identificador(), revision: identificador() });
  private ingresoUid = crypto.randomUUID();

  protected registrar(): void {
    const csrf = this.operacion.csrf('operar-inventario');
    if (!csrf) return;
    const { origen, origenUid, caducidad, ...campos } = this.unidad.getRawValue();
    const fecha = new Date(caducidad);
    if (this.unidad.invalid || !this.componentes.some(componente => componente.codigo === campos.componente) ||
        !Number.isFinite(fecha.getTime()) || fecha.getTime() <= Date.now()) {
      this.operacion.rechazar('Revisa los datos, la ubicación y la caducidad futura.'); return;
    }
    const datos = { ...campos, caducidad: fecha.toISOString() };
    this.operacion.iniciar();
    const peticion = origen === 'donacion' ? this.api.ingresarUnidad({ ...datos, uid: this.ingresoUid, donacionUid: origenUid }, csrf)
      : this.api.procesarComponente(origenUid, datos, csrf);
    peticion.pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => {
        if (!respuesta?.uid || !UID.test(respuesta.uid) ||
            (origen === 'donacion' && respuesta.uid.toLowerCase() !== this.ingresoUid.toLowerCase())) {
          this.operacion.terminar(); this.operacion.rechazar('La API no confirmó el UID de la unidad. Consulta inventario antes de repetir.'); return;
        }
        this.unidad.reset({ origen, origenUid });
        this.ingresoUid = crypto.randomUUID();
        this.bloqueo.controls.uid.setValue(respuesta.uid);
        this.operacion.terminar(`Unidad registrada, pendiente de liberación. UID: ${respuesta.uid}`);
      },
      error: error => this.operacion.fallar(error),
    });
  }

  protected bloquear(): void {
    const csrf = this.operacion.csrf('operar-inventario');
    if (!csrf) return;
    const { uid, codigo: razon, motivo } = this.bloqueo.getRawValue();
    if (this.bloqueo.invalid || !motivo.trim()) { this.operacion.rechazar('Indica la unidad, el código y el motivo de bloqueo.'); return; }
    this.operacion.iniciar();
    this.api.bloquearComponente(uid, razon, motivo.trim(), csrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => this.operacion.terminar(`Unidad bloqueada. Solicitudes afectadas: ${respuesta.solicitudesAfectadas.length}.`),
      error: error => this.operacion.fallar(error),
    });
  }

  protected registrarRevision(): void {
    const csrf = this.operacion.csrf('registrar-revision-liberacion');
    if (!csrf) return;
    const { unidad, resultadoAboUid, resultadoRhUid, validaHasta, referencia } = this.revision.getRawValue();
    const vigencia = new Date(validaHasta);
    if (this.revision.invalid || resultadoAboUid.toLowerCase() === resultadoRhUid.toLowerCase() || !referencia.trim()
        || !Number.isFinite(vigencia.getTime()) || vigencia.getTime() <= Date.now()) {
      this.operacion.rechazar('Revisa los resultados, la referencia de aprobación y la vigencia futura.'); return;
    }
    const datos = { resultadoAboUid, resultadoRhUid, validaHasta: vigencia.toISOString(), referencia: referencia.trim() };
    const contenido = JSON.stringify([unidad, datos]);
    if (this.revisionPendiente && this.revisionPendiente.contenido !== contenido) {
      this.operacion.rechazar('Hay una revisión sin confirmar. Reintenta con los datos originales.'); return;
    }
    const uid = this.revisionPendiente?.uid ?? crypto.randomUUID();
    this.revisionPendiente = { contenido, uid };
    this.operacion.iniciar();
    this.api.registrarRevisionLiberacion(unidad, uid, datos, csrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => {
        if (respuesta?.uid?.toLowerCase() !== uid.toLowerCase()) {
          this.operacion.terminar(); this.operacion.rechazar('La API no confirmó la revisión. Reintenta con los mismos datos.'); return;
        }
        this.revisionPendiente = null;
        this.liberacion.patchValue({ uid: unidad, revision: uid });
        this.revision.reset();
        this.operacion.terminar(`Revisión registrada. UID: ${uid}`);
      },
      error: error => {
        this.operacion.fallar(error);
        if (this.operacion.errorDefinitivo(error)) this.revisionPendiente = null;
      },
    });
  }

  protected liberar(): void {
    const csrf = this.operacion.csrf('revision-clinica');
    if (!csrf) return;
    const { uid, revision } = this.liberacion.getRawValue();
    if (this.liberacion.invalid) { this.operacion.rechazar('Indica el UID de la unidad y el UID de revisión vigente.'); return; }
    this.operacion.iniciar();
    this.api.liberarComponente(uid, revision, csrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: () => this.operacion.terminar('Liberación registrada.'),
      error: error => this.operacion.fallar(error),
    });
  }
}
