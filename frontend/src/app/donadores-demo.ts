import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { SesionPersonal, esCuenta } from './sesion-personal';
import { BancoSangreApi, DonadorDemo, HistorialDonadorDemo } from './banco-sangre-api';

const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
@Component({ selector: 'app-donadores-demo', imports: [DatePipe, ReactiveFormsModule], templateUrl: './donadores-demo.html' })
export class DonadoresDemo {
  private readonly api = inject(BancoSangreApi);
  protected readonly personal = inject(ActivatedRoute, { optional: true })?.snapshot?.data?.['personal'] === true;
  private readonly sesion = this.personal ? inject(SesionPersonal) : null;
  private readonly vida = inject(DestroyRef);
  protected readonly registro = new FormGroup({ referencia: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(64)] }),
    nombre: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(100)] }) });
  protected readonly consulta = new FormGroup({ uid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }) });
  protected readonly evaluacion = new FormGroup({
    donadorUid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    decision: new FormControl(this.personal ? '' : 'ELIGIBLE', { nonNullable: true, validators: Validators.required }),
    motivo: new FormControl('', { nonNullable: true, validators: Validators.maxLength(500) }),
  });
  protected readonly extraccion = new FormGroup({
    donadorUid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    evaluacionUid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    resultado: new FormControl(this.personal ? '' : 'COMPLETED', { nonNullable: true, validators: Validators.required }),
    inicio: new FormControl('', { nonNullable: true, validators: Validators.required }),
    fin: new FormControl('', { nonNullable: true, validators: Validators.required }),
    incidencia: new FormControl('', { nonNullable: true, validators: Validators.maxLength(500) }),
    destino: new FormControl('', { nonNullable: true, validators: Validators.maxLength(500) }),
  });
  protected readonly muestra = new FormGroup({
    donacionUid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    muestraUid: new FormControl<string>(this.personal ? '' : crypto.randomUUID(), { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    fecha: new FormControl('', { nonNullable: true, validators: Validators.required }),
  });
  protected readonly resultado = new FormGroup({
    muestraUid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    prueba: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(40), Validators.pattern(/^[A-Za-z0-9_-]+$/)] }),
    resultado: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(40), Validators.pattern(/^[A-Za-z0-9_-]+$/)] }),
  });
  protected readonly procesando = signal(false);
  protected readonly error = signal('');
  protected readonly registrado = signal<DonadorDemo | null>(null);
  protected readonly historial = signal<HistorialDonadorDemo | null>(null);
  protected readonly mensaje = signal('');

  protected puede(capacidad: string): boolean {
    const cuenta = this.sesion?.estado();
    return this.personal && !!cuenta && esCuenta(cuenta) && cuenta.capacidades.includes(capacidad);
  }

  private csrf(): string {
    const cuenta = this.sesion?.estado();
    return cuenta && esCuenta(cuenta) ? cuenta.tokenCsrf : '';
  }

  protected guardar(): void {
    if (this.procesando() || (this.personal && !this.puede('gestion-donadores'))) return;
    const d = this.registro.getRawValue();
    this.error.set(''); this.registrado.set(null);
    if (this.registro.invalid || !d.referencia.trim() || !d.nombre.trim()) {
      this.registro.markAllAsTouched(); this.error.set('Indica una referencia y un nombre.'); return;
    }
    this.procesando.set(true);
    const referencia = d.referencia.trim();
    const nombre = d.nombre.trim();
    const registro = this.personal ? this.api.registrarDonador(referencia, nombre, this.csrf()) : this.api.registrarDonadorDemo(referencia, nombre);
    registro.pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: donador => {
        this.procesando.set(false);
        this.registrado.set(donador);
        this.historial.set(null);
        this.consulta.controls.uid.setValue(donador.uid);
        this.evaluacion.controls.donadorUid.setValue(donador.uid);
        this.extraccion.patchValue({ donadorUid: donador.uid, evaluacionUid: '' });
      },
      error: error => this.mostrarError(error),
    });
  }
  protected consultar(): void {
    if (this.procesando()) return;
    const campo = this.consulta.controls.uid; campo.setValue(campo.value.trim());
    this.error.set(''); this.historial.set(null);
    if (this.consulta.invalid) { campo.markAsTouched(); this.error.set('Indica un UID de donador válido.'); return; }
    this.procesando.set(true);
    const historial = this.personal ? this.api.historialDonador(campo.value) : this.api.historialDonadorDemo(campo.value);
    historial.pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: dato => {
        this.procesando.set(false);
        this.historial.set(dato);
        this.evaluacion.controls.donadorUid.setValue(dato.donador.uid);
        const ultimaEvaluacion = dato.eventos.find(evento => evento.tipo === 'Evaluación');
        this.extraccion.patchValue({ donadorUid: dato.donador.uid,
          evaluacionUid: ultimaEvaluacion?.codigo === 'ELIGIBLE' ? ultimaEvaluacion.uid ?? '' : '' });
      },
      error: error => this.mostrarError(error),
    });
  }
  protected evaluar(): void {
    if (this.procesando() || (this.personal && !this.puede('evaluar-donador'))) return;
    this.error.set(''); this.mensaje.set('');
    const d = this.evaluacion.getRawValue();
    if (this.evaluacion.invalid || !['ELIGIBLE', 'DEFERRED', 'INELIGIBLE'].includes(d.decision) || (d.decision !== 'ELIGIBLE' && !d.motivo.trim())) {
      this.evaluacion.markAllAsTouched(); this.error.set('Indica un UID válido y un motivo cuando la decisión sea diferida o no elegible.'); return;
    }
    this.procesando.set(true);
    const motivo = d.motivo.trim() || null;
    const evaluacion = this.personal
      ? this.api.evaluarDonador(d.donadorUid, d.decision, motivo, this.csrf())
      : this.api.evaluarDonadorDemo(d.donadorUid, d.decision, motivo);
    evaluacion.pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => {
        this.procesando.set(false);
        if (!respuesta?.evaluacionUid || !UID.test(respuesta.evaluacionUid)) { this.error.set('No se recibió un UID de evaluación válido. Consulta el historial antes de repetir.'); return; }
        this.extraccion.controls.donadorUid.setValue(d.donadorUid);
        this.extraccion.controls.evaluacionUid.setValue(d.decision === 'ELIGIBLE' ? respuesta.evaluacionUid : '');
        this.consulta.controls.uid.setValue(d.donadorUid);
        this.mensaje.set(`Evaluación registrada. UID: ${respuesta.evaluacionUid}. ${d.decision === 'ELIGIBLE' ? 'Evaluación elegible.' : 'La extracción requiere una evaluación elegible.'}`);
      },
      error: error => this.mostrarError(error, true),
    });
  }
  protected extraer(): void {
    if (this.procesando() || (this.personal && !this.puede('gestion-donadores'))) return;
    this.error.set(''); this.mensaje.set('');
    const d = this.extraccion.getRawValue(); const inicio = new Date(d.inicio); const fin = new Date(d.fin);
    if (this.extraccion.invalid || !['COMPLETED', 'INCOMPLETE', 'STOPPED'].includes(d.resultado) ||
        !Number.isFinite(inicio.getTime()) || !Number.isFinite(fin.getTime()) || fin < inicio || fin.getTime() > Date.now() ||
        (d.resultado !== 'COMPLETED' && (!d.incidencia.trim() || !d.destino.trim()))) {
      this.extraccion.markAllAsTouched(); this.error.set('Revisa los UID y las fechas. Si la extracción no terminó, indica incidencia y destino.'); return;
    }
    this.procesando.set(true);
    const datos = { evaluacionUid: d.evaluacionUid, resultado: d.resultado,
      inicio: inicio.toISOString(), fin: fin.toISOString(), incidencia: d.incidencia.trim() || null,
      destino: d.destino.trim() || null };
    const extraccion = this.personal
      ? this.api.registrarExtraccion(d.donadorUid, datos, this.csrf())
      : this.api.registrarExtraccionDemo(d.donadorUid, datos);
    extraccion.pipe(takeUntilDestroyed(this.vida)).subscribe({
        next: respuesta => {
          this.procesando.set(false);
          if (!respuesta?.extraccionUid || !UID.test(respuesta.extraccionUid)) {
            this.error.set('No se recibió un UID de extracción válido. Consulta el historial antes de repetir.');
            return;
          }
          this.consulta.controls.uid.setValue(d.donadorUid);
          if (!this.personal) this.muestra.controls.donacionUid.setValue(respuesta.extraccionUid);
          const operacion = this.personal ? 'Extracción registrada' : 'Extracción ficticia registrada';
          this.mensaje.set(`${operacion}. UID: ${respuesta.extraccionUid}.`);
        },
        error: error => this.mostrarError(error, true),
      });
  }
  protected guardarMuestra(): void {
    if (this.personal || this.procesando()) return;
    this.error.set(''); this.mensaje.set('');
    const d = this.muestra.getRawValue(); const fecha = new Date(d.fecha);
    if (this.muestra.invalid || !Number.isFinite(fecha.getTime()) || fecha.getTime() > Date.now()) {
      this.muestra.markAllAsTouched(); this.error.set('Revisa los UID y la fecha de recolección, que no puede estar en el futuro.'); return;
    }
    this.procesando.set(true);
    this.api.registrarMuestraDemo(d.muestraUid, d.donacionUid, fecha.toISOString()).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => { this.procesando.set(false);
        if (!respuesta?.uid || respuesta.uid.toLowerCase() !== d.muestraUid.toLowerCase()) { this.error.set('No se pudo confirmar la muestra. Verifica su estado antes de repetir.'); return; }
        this.resultado.controls.muestraUid.setValue(respuesta.uid); this.mensaje.set(`Muestra ficticia registrada. UID: ${respuesta.uid}.`); },
      error: error => { this.procesando.set(false); const codigo = error instanceof HttpErrorResponse ? error.status : 0;
        this.error.set(codigo === 409 ? 'El UID de muestra ya está registrado; verifica la muestra antes de continuar.' :
          codigo === 404 ? 'No se encontró la donación.' : 'No se pudo confirmar la muestra. Verifica antes de repetir.'); },
    });
  }
  protected guardarResultado(): void {
    if (this.personal || this.procesando()) return;
    this.error.set(''); this.mensaje.set('');
    const d = this.resultado.getRawValue();
    const prueba = d.prueba.toUpperCase(); const valor = d.resultado.toUpperCase();
    if (this.resultado.invalid || (prueba === 'DEMO_ABO' && !['O', 'A', 'B', 'AB'].includes(valor)) ||
        (prueba === 'DEMO_RH' && !['POS', 'NEG'].includes(valor))) {
      this.resultado.markAllAsTouched(); this.error.set('Indica el UID de muestra y selecciona un resultado válido para la prueba.'); return;
    }
    this.procesando.set(true);
    this.api.registrarResultadoDemo(d.muestraUid, prueba, valor).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => { this.procesando.set(false);
        if (!respuesta?.uid || !UID.test(respuesta.uid)) { this.error.set('No se recibió un UID de resultado válido. Verifica antes de repetir.'); return; }
        this.mensaje.set(`Resultado de laboratorio ficticio registrado. UID: ${respuesta.uid}. No habilita unidades automáticamente.`); },
      error: error => { this.procesando.set(false); const codigo = error instanceof HttpErrorResponse ? error.status : 0;
        this.error.set(codigo === 409 ? 'La prueba no está habilitada, la muestra fue rechazada o ya existe un resultado que requiere corrección.' :
          codigo === 404 ? 'No se encontró la muestra.' : 'No se pudo confirmar el resultado. Verifica su estado antes de repetir.'); },
    });
  }
  private mostrarError(error: unknown, operacion = false): void {
    this.procesando.set(false); const codigo = error instanceof HttpErrorResponse ? error.status : 0;
    if (codigo === 401 && this.personal) { this.sesion?.invalidar(); this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.'); }
    else if (codigo === 403) this.error.set('Tu cuenta no tiene permiso para esta operación.');
    else if (codigo === 404) this.error.set(this.personal ? 'No se encontró el donador.' : 'No se encontró el donador de prueba.');
    else if (codigo === 409) this.error.set(operacion ? 'Comprueba que la última evaluación sea elegible, que la extracción empiece después de la evaluación y que no esté ya registrada.' : 'Esa referencia ya está asociada a otro nombre.');
    else if (codigo === 400) this.error.set('La API rechazó los datos. Revísalos e inténtalo de nuevo.');
    else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera e inténtalo de nuevo.');
    else this.error.set(operacion ? 'No se pudo confirmar la operación. Consulta el historial antes de repetirla.' : 'No se pudo completar la operación.');
  }
}
