import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { BancoSangreApi, EntregaSuministro } from './banco-sangre-api';
import { SesionPersonal, esCuenta } from './sesion-personal';

const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
@Component({ selector: 'app-suministro-personal', imports: [ReactiveFormsModule], templateUrl: './suministro-personal.html' })
export class SuministroPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  protected readonly procesando = signal(false);
  protected readonly error = signal('');
  protected readonly mensaje = signal('');
  protected readonly entrega = signal<EntregaSuministro | null>(null);
  protected readonly reserva = new FormGroup({
    folio: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(80)] }),
    unidad: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
  });
  protected readonly cruce = new FormGroup({
    folio: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(80)] }),
    unidad: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    muestra: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    resultado: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
  });
  protected readonly despacho = new FormGroup({
    folio: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(80)] }),
    operacion: new FormControl(crypto.randomUUID(), { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    unidades: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(1900)] }),
  });

  private readonly crucePosterior: boolean;

  constructor() {
    const ruta = inject(ActivatedRoute, { optional: true });
    const parametros = ruta?.snapshot.queryParamMap;
    this.crucePosterior = parametros?.get('seguimiento') === '1';
    const folio = parametros?.get('folio')?.slice(0, 80) ?? '';
    const referencia = parametros?.get('unidad') ?? '';
    const unidad = UID.test(referencia) ? referencia : '';
    this.reserva.patchValue({ folio, unidad });
    this.cruce.patchValue({ folio, unidad });
    this.despacho.patchValue({ folio });
  }

  protected puede(capacidad: string): boolean {
    const cuenta = this.sesion.estado();
    return esCuenta(cuenta) && cuenta.capacidades.includes(capacidad);
  }

  protected registrarCruce(): void {
    const cuenta = this.sesion.estado();
    if (!esCuenta(cuenta) || !cuenta.capacidades.includes('registrar-cruce') || this.procesando()) return;
    this.error.set('');
    this.mensaje.set('');
    this.entrega.set(null);
    const { folio, unidad, muestra, resultado } = this.cruce.getRawValue();
    if (this.cruce.invalid || !folio.trim() || (resultado !== 'compatible' && resultado !== 'incompatible')) {
      this.cruce.markAllAsTouched();
      this.error.set('Indica el folio, los UID de unidad y muestra y el resultado del cruce.');
      return;
    }
    this.procesando.set(true);
    const compatible = resultado === 'compatible';
    this.api.registrarCruce(folio.trim(), unidad, muestra, compatible, cuenta.tokenCsrf)
      .pipe(takeUntilDestroyed(this.vida)).subscribe({
        next: () => {
          this.procesando.set(false);
          if (compatible) this.mensaje.set('Cruce compatible registrado.');
          else this.mensaje.set(this.crucePosterior ? 'Cruce posterior incompatible registrado para la unidad despachada.'
            : 'Cruce incompatible registrado. Revisa otra unidad para este folio.');
        },
        error: error => this.mostrarError(error),
      });
  }

  protected cambiarReserva(accion: 'reservar' | 'cerrar'): void {
    const cuenta = this.sesion.estado();
    if (!esCuenta(cuenta) || !cuenta.capacidades.includes('despacho') || this.procesando()) return;
    this.error.set(''); this.mensaje.set(''); this.entrega.set(null);
    const datos = this.reserva.getRawValue();
    if (this.reserva.invalid || !datos.folio.trim()) { this.reserva.markAllAsTouched(); this.error.set('Indica un folio y un UID de unidad válidos.'); return; }
    this.procesando.set(true);
    const peticion = accion === 'reservar' ? this.api.reservarUnidad(datos.folio.trim(), datos.unidad, cuenta.tokenCsrf)
      : this.api.cerrarReserva(datos.folio.trim(), datos.unidad, cuenta.tokenCsrf);
    peticion.pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: () => { this.procesando.set(false); this.mensaje.set(accion === 'reservar' ? 'Reserva registrada.' : 'Reserva cerrada.'); },
      error: error => this.mostrarError(error),
    });
  }

  protected entregar(): void {
    const cuenta = this.sesion.estado();
    if (!esCuenta(cuenta) || !cuenta.capacidades.includes('despacho') || this.procesando()) return;
    this.error.set(''); this.mensaje.set(''); this.entrega.set(null);
    const datos = this.despacho.getRawValue();
    const unidades = datos.unidades.split(/[\s,]+/).filter(Boolean).map(u => u.toLowerCase());
    if (this.despacho.invalid || !datos.folio.trim() || unidades.length < 1 || unidades.length > 50 ||
        unidades.some(u => !UID.test(u)) || new Set(unidades).size !== unidades.length) {
      this.despacho.markAllAsTouched(); this.error.set('Indica un folio, un UID de operación y entre 1 y 50 UID de unidad válidos y distintos.'); return;
    }
    this.procesando.set(true);
    const folio = datos.folio.trim();
    this.api.entregarUnidades(folio, datos.operacion, unidades, cuenta.tokenCsrf)
      .pipe(takeUntilDestroyed(this.vida)).subscribe({
        next: entrega => {
          this.procesando.set(false);
          const recibidas = entrega?.unidades;
          if (typeof entrega?.folioEntrega !== 'string' || !entrega.folioEntrega.trim() ||
              typeof entrega.folioSolicitud !== 'string' || entrega.folioSolicitud.toUpperCase() !== folio.toUpperCase() ||
              !Array.isArray(recibidas) || recibidas.length !== unidades.length ||
              recibidas.some(u => typeof u !== 'string' || !unidades.includes(u.toLowerCase())) ||
              new Set(recibidas.map(u => u.toLowerCase())).size !== unidades.length) {
            this.error.set('La respuesta no confirma los datos de la entrega. Conserva el UID y verifica el resultado antes de continuar.'); return;
          }
          this.entrega.set(entrega); this.mensaje.set('Entrega registrada. Conserva el folio de entrega.');
        },
        error: error => this.mostrarError(error),
      });
  }

  protected nuevaOperacion(): void {
    if (this.procesando()) return;
    this.despacho.controls.operacion.setValue(crypto.randomUUID());
    this.entrega.set(null); this.mensaje.set(''); this.error.set('');
  }

  private mostrarError(error: unknown): void {
    this.procesando.set(false);
    const codigo = error instanceof HttpErrorResponse ? error.status : 0;
    if (codigo === 401) { this.sesion.invalidar(); this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.'); }
    else if (codigo === 403) this.error.set('Tu cuenta no tiene permiso para esta operación.');
    else if (codigo === 404) this.error.set('No se encontró la solicitud o la unidad.');
    else if (codigo === 409) this.error.set('La operación presenta un conflicto. Revisa el estado de la solicitud y de las unidades antes de continuar.');
    else if (codigo === 400) this.error.set('La API rechazó los datos. Revisa la solicitud y las unidades.');
    else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera un momento e inténtalo de nuevo.');
    else this.error.set('No se pudo confirmar la operación. Conserva el UID y los mismos datos antes de reintentar.');
  }
}
