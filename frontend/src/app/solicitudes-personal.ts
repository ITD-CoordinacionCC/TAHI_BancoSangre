import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Subject, catchError, map, of, startWith, switchMap } from 'rxjs';
import {
  BancoSangreApi, COMPONENTES, PrioridadSolicitud, RevisionSolicitud, SolicitudEnCola,
} from './banco-sangre-api';
import { SesionPersonal, esCuenta } from './sesion-personal';

type EstadoCola =
  | { estado: 'consultando' }
  | { estado: 'lista'; solicitudes: SolicitudEnCola[] }
  | { estado: 'error'; mensaje: string };

type DatosRevision = Omit<RevisionSolicitud, 'operacionUid'>;

const VALIDAR_UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

@Component({
  selector: 'app-solicitudes-personal',
  imports: [DatePipe, ReactiveFormsModule, RouterLink],
  templateUrl: './solicitudes-personal.html',
  styleUrl: './solicitudes-personal.css',
})
export class SolicitudesPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  private readonly recargar = new Subject<void>();
  private ultimoEnvio?: RevisionSolicitud;

  protected readonly cola = signal<EstadoCola>({ estado: 'consultando' });
  protected readonly seleccion = signal<SolicitudEnCola | null>(null);
  protected readonly guardando = signal(false);
  protected readonly error = signal('');
  protected readonly confirmacion = signal('');
  protected readonly busqueda = signal('');
  protected readonly prioridad = signal<'todas' | PrioridadSolicitud>('todas');
  protected readonly puedeConsultarInventario = computed(() => {
    const cuenta = this.sesion.estado();
    return esCuenta(cuenta) && cuenta.capacidades.includes('consulta-inventario');
  });
  protected readonly puedeRevisar = computed(() => {
    const cuenta = this.sesion.estado();
    return esCuenta(cuenta) && cuenta.capacidades.includes('revision-clinica');
  });
  protected readonly visibles = computed(() => {
    const filtro = this.busqueda().trim().toLowerCase();
    const prioridad = this.prioridad();
    const cola = this.cola();
    if (cola.estado !== 'lista') return [];
    return cola.solicitudes.filter(solicitud =>
      (prioridad === 'todas' || solicitud.prioridad === prioridad) &&
      (solicitud.folio.toLowerCase().includes(filtro) ||
        this.nombreComponente(solicitud.componente).toLowerCase().includes(filtro)),
    );
  });
  protected readonly revision = new FormGroup({
    decision: new FormControl<DatosRevision['decision'] | ''>('', { nonNullable: true, validators: Validators.required }),
    prioridad: new FormControl<PrioridadSolicitud>('NORMAL', { nonNullable: true }),
    motivo: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(500)] }),
    triageUid: new FormControl('', { nonNullable: true, validators: Validators.pattern(VALIDAR_UID) }),
  });

  constructor() {
    this.recargar.pipe(
      startWith(undefined),
      switchMap(() => this.api.colaSolicitudes().pipe(
        map((solicitudes): EstadoCola => ({ estado: 'lista', solicitudes })),
        startWith<EstadoCola>({ estado: 'consultando' }),
        catchError((error: unknown) => of<EstadoCola>({
          estado: 'error',
          mensaje: this.mensajeHttp(error, 'consultar la bandeja'),
        })),
      )),
      takeUntilDestroyed(this.vida),
    ).subscribe(cola => this.cola.set(cola));
  }

  protected actualizar(): void {
    this.recargar.next();
  }

  protected filtrarPrioridad(valor: string): void {
    this.prioridad.set(valor === 'URGENTE' || valor === 'NORMAL' ? valor : 'todas');
  }

  protected editar(solicitud: SolicitudEnCola): void {
    if (this.guardando() || !this.puedeRevisar()) return;
    this.seleccion.set(solicitud);
    this.revision.reset({ prioridad: solicitud.prioridad });
    this.ultimoEnvio = undefined;
    this.error.set('');
    this.confirmacion.set('');
  }

  protected cerrar(): void {
    this.seleccion.set(null);
    this.ultimoEnvio = undefined;
    this.error.set('');
  }

  protected guardar(): void {
    const cuenta = this.sesion.estado();
    const solicitud = this.seleccion();
    if (!esCuenta(cuenta) || !this.puedeRevisar() || !solicitud || this.guardando()) return;

    const datos = this.revision.getRawValue();
    const motivo = datos.motivo.trim();
    if (this.revision.invalid || !datos.decision || !motivo) {
      this.revision.markAllAsTouched();
      this.error.set('Selecciona una decisión y escribe un motivo. Si agregas una referencia de Triage, usa un UID válido.');
      return;
    }

    const triageUid = datos.triageUid.toLowerCase() || undefined;
    const anterior = this.ultimoEnvio;
    const operacionUid = anterior?.decision === datos.decision && anterior.prioridad === datos.prioridad &&
      anterior.motivo === motivo && anterior.triageUid === triageUid ? anterior.operacionUid : crypto.randomUUID();
    const peticion: RevisionSolicitud = { operacionUid, decision: datos.decision, prioridad: datos.prioridad, motivo, triageUid };
    this.ultimoEnvio = peticion;
    this.error.set('');
    this.guardando.set(true);
    this.api.revisarSolicitud(solicitud.folio, peticion, cuenta.tokenCsrf)
      .pipe(takeUntilDestroyed(this.vida))
      .subscribe({
        next: () => {
          this.guardando.set(false);
          this.cerrar();
          this.confirmacion.set('Revisión registrada.');
          this.actualizar();
        },
        error: (error: unknown) => {
          this.guardando.set(false);
          this.error.set(this.mensajeHttp(error, 'guardar la revisión'));
        },
      });
  }

  protected nombreComponente(codigo: string): string {
    return COMPONENTES.find(componente => componente.codigo === codigo)?.nombre ?? codigo;
  }

  private mensajeHttp(error: unknown, accion: string): string {
    const estado = error instanceof HttpErrorResponse ? error.status : 0;
    if (estado === 401) {
      this.sesion.invalidar();
      return 'Tu sesión venció. Vuelve a iniciar sesión con Seguridad.';
    }
    if (estado === 403) return 'Tu cuenta no tiene permiso para esta operación.';
    if (estado === 404) return 'El recurso ya no está disponible. Actualiza la bandeja.';
    if (estado === 409) return 'El estado del folio o de la operación cambió. Actualiza la bandeja antes de continuar.';
    if (estado === 400) return 'La API rechazó la solicitud. Revisa los datos o recarga la página para renovar la sesión.';
    if (estado === 429) return 'Se alcanzó el límite de peticiones. Espera un momento y vuelve a intentarlo.';
    return `No se pudo ${accion}. Inténtalo de nuevo.`;
  }
}
