import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { BancoSangreApi, DevolucionPersonal } from './banco-sangre-api';
import { EstadoOperacionPersonal, UID } from './estado-operacion-personal';

const identificador = () => new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] });
const texto = (maximo: number) => new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(maximo)] });

@Component({ selector: 'app-operaciones-clinicas-personal', imports: [ReactiveFormsModule],
  templateUrl: './operaciones-clinicas-personal.html', providers: [EstadoOperacionPersonal] })
export class OperacionesClinicasPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly vida = inject(DestroyRef);
  protected readonly operacion = inject(EstadoOperacionPersonal);
  protected readonly detalle = signal<DevolucionPersonal | null>(null);
  private recepcionPendiente: { uid: string; condicion: string; operacionUid: string } | null = null;
  protected readonly devolucion = new FormGroup({ uid: identificador(), condicion: texto(500) });
  private resolucionPendiente: { solicitud: string; uid: string } | null = null;
  protected readonly disposicion = new FormGroup({
    decision: texto(24), motivo: texto(500), evidencia: new FormControl('', { nonNullable: true, validators: Validators.maxLength(500) }),
  });
  protected readonly seguimiento = new FormGroup({
    uid: identificador(), hallazgos: texto(2000), acciones: texto(2000),
    pendiente: new FormControl(true, { nonNullable: true }), unidades: new FormControl('', { nonNullable: true, validators: Validators.maxLength(1900) }),
  });
  protected readonly cierre = new FormGroup({ uid: identificador(), resolucion: texto(2000) });

  protected consultar(): void {
    const uid = this.devolucion.controls.uid.value.trim();
    if ((!this.operacion.puede('recibir-devoluciones') && !this.operacion.puede('resolver-devoluciones')) || this.operacion.procesando()) return;
    this.detalle.set(null);
    if (!UID.test(uid)) { this.operacion.rechazar('Indica el UID de la devolución.'); return; }
    this.operacion.iniciar();
    this.api.consultarDevolucion(uid).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: dato => {
        this.operacion.terminar();
        this.detalle.set(dato);
        if (dato.estado !== 'recibida_en_revision' && dato.codigoResolucion) this.resolucionPendiente = null;
      },
      error: error => this.operacion.fallar(error),
    });
  }

  protected recibir(): void {
    const csrf = this.operacion.csrf('recibir-devoluciones');
    if (!csrf) return;
    const { uid, condicion } = this.devolucion.getRawValue();
    const observacion = condicion.trim();
    if (this.devolucion.invalid || !observacion) { this.operacion.rechazar('Indica la devolución y la condición observada.'); return; }
    const pendiente = this.recepcionPendiente;
    if (pendiente && (pendiente.uid !== uid || pendiente.condicion !== observacion)) {
      this.operacion.rechazar('Hay una recepción sin confirmar. Consulta su estado y reintenta con los datos originales.');
      return;
    }
    const operacionUid = pendiente?.operacionUid ?? crypto.randomUUID();
    this.recepcionPendiente = { uid, condicion: observacion, operacionUid };
    this.operacion.iniciar();
    this.api.recibirDevolucion(uid, operacionUid, observacion, csrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => {
        if (respuesta?.uid?.toLowerCase() !== uid.toLowerCase() || respuesta.estado !== 'recibida_en_revision') {
          this.operacion.terminar(); this.operacion.rechazar('La API no confirmó la recepción. Consulta y conserva los datos originales.'); return;
        }
        this.recepcionPendiente = null;
        this.detalle.set(null);
        this.operacion.terminar('Devolución recibida en revisión.');
      },
      error: error => {
        this.operacion.fallar(error);
        if (this.operacion.errorDefinitivo(error)) this.recepcionPendiente = null;
      },
    });
  }

  protected resolver(): void {
    const csrf = this.operacion.csrf('resolver-devoluciones');
    const detalle = this.detalle();
    if (!csrf || detalle?.estado !== 'recibida_en_revision') return;
    const datos = this.disposicion.getRawValue();
    const motivo = datos.motivo.trim();
    const evidencia = datos.evidencia.trim() || null;
    const estados: Record<string, string> = { REINCORPORAR: 'aceptada', RECHAZAR: 'rechazada', BAJA: 'baja' };
    if (this.disposicion.invalid || !['REINCORPORAR', 'RECHAZAR', 'BAJA'].includes(datos.decision) || !motivo ||
        (datos.decision === 'REINCORPORAR' && !evidencia)) {
      this.operacion.rechazar('Indica la decisión y el motivo. La reincorporación requiere evidencia.');
      return;
    }
    const solicitud = JSON.stringify([detalle.uid, datos.decision, motivo, evidencia]);
    if (this.resolucionPendiente && this.resolucionPendiente.solicitud !== solicitud) {
      this.operacion.rechazar('Hay una resolución sin confirmar. Consulta su estado antes de cambiar los datos.');
      return;
    }
    const operacionUid = this.resolucionPendiente?.uid ?? crypto.randomUUID();
    this.resolucionPendiente = { solicitud, uid: operacionUid };
    this.operacion.iniciar();
    this.api.resolverDevolucion(detalle.uid, { operacionUid, disposicion: datos.decision, motivo, evidencia }, csrf)
      .pipe(takeUntilDestroyed(this.vida)).subscribe({
        next: respuesta => {
          if (respuesta?.uid?.toLowerCase() !== detalle.uid.toLowerCase() || respuesta.estado !== estados[datos.decision] ||
              respuesta.codigoResolucion !== datos.decision) {
            this.operacion.terminar(); this.operacion.rechazar('Verifica la resolución antes de repetir.'); return;
          }
          this.resolucionPendiente = null;
          this.detalle.set(respuesta);
          this.disposicion.reset();
          this.operacion.terminar('Resolución registrada.');
        },
        error: error => {
          this.operacion.fallar(error);
          if (this.operacion.errorDefinitivo(error)) this.resolucionPendiente = null;
        },
      });
  }

  protected seguir(): void {
    const csrf = this.operacion.csrf('hemovigilancia');
    if (!csrf) return;
    const { uid, hallazgos, acciones, pendiente, unidades } = this.seguimiento.getRawValue();
    const lista = unidades.toLowerCase().split(/[\s,]+/).filter(Boolean);
    if (this.seguimiento.invalid || !hallazgos.trim() || !acciones.trim() || lista.length > 50 ||
        lista.some(unidad => !UID.test(unidad)) || new Set(lista).size !== lista.length) {
      this.operacion.rechazar('Revisa el reporte, los hallazgos, las acciones y los UID de unidades.'); return;
    }
    this.operacion.iniciar();
    this.api.seguirEvento(uid, { hallazgos: hallazgos.trim(), acciones: acciones.trim(), pendiente, unidades: lista }, csrf)
      .pipe(takeUntilDestroyed(this.vida)).subscribe({
        next: respuesta => {
          if (!respuesta?.uid || !UID.test(respuesta.uid)) {
            this.operacion.terminar(); this.operacion.rechazar('La API no confirmó el seguimiento. Verifica el reporte.'); return;
          }
          this.cierre.controls.uid.setValue(uid);
          this.operacion.terminar(`Seguimiento registrado. UID: ${respuesta.uid}`);
        },
        error: error => this.operacion.fallar(error),
      });
  }

  protected cerrar(): void {
    const csrf = this.operacion.csrf('hemovigilancia');
    if (!csrf) return;
    const { uid, resolucion } = this.cierre.getRawValue();
    if (this.cierre.invalid || !resolucion.trim()) { this.operacion.rechazar('Indica el UID del reporte y la resolución.'); return; }
    this.operacion.iniciar();
    this.api.cerrarEvento(uid, resolucion.trim(), csrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: () => this.operacion.terminar('Reporte cerrado.'),
      error: error => this.operacion.fallar(error),
    });
  }
}
