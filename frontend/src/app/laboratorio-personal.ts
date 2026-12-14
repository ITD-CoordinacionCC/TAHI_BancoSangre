import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { BancoSangreApi } from './banco-sangre-api';
import { SesionPersonal, esCuenta } from './sesion-personal';

const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const identificador = () => new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] });
const codigo = () => new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(/^[A-Za-z0-9_-]{1,40}$/)] });

@Component({ selector: 'app-laboratorio-personal', imports: [ReactiveFormsModule], templateUrl: './laboratorio-personal.html' })
export class LaboratorioPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  private muestraUid = crypto.randomUUID();
  protected readonly procesando = signal(false);
  protected readonly error = signal('');
  protected readonly acuse = signal('');
  protected readonly muestra = new FormGroup({
    origen: new FormControl('solicitud', { nonNullable: true }),
    origenUid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(36)] }), tipo: codigo(),
    fecha: new FormControl('', { nonNullable: true, validators: Validators.required }),
  });
  protected readonly analisis = new FormGroup({
    uid: identificador(), prueba: codigo(), resultado: codigo(),
    valor: new FormControl('', { nonNullable: true, validators: Validators.maxLength(200) }),
    final: new FormControl(false, { nonNullable: true }),
    sustituyeUid: new FormControl('', { nonNullable: true, validators: Validators.pattern(UID) }),
    motivo: new FormControl('', { nonNullable: true, validators: Validators.maxLength(500) }),
  });

  protected guardarMuestra(): void {
    if (this.procesando()) return;
    const { origen, origenUid, tipo, fecha: recoleccion } = this.muestra.getRawValue();
    const referencia = origenUid.trim();
    const esFolio = origen === 'solicitud' && /^SOL-(?!0{32}$)[0-9a-f]{32}$/i.test(referencia);
    const fecha = new Date(recoleccion);
    if (this.muestra.invalid || !['donacion', 'unidad', 'solicitud'].includes(origen) || (!esFolio && !UID.test(referencia)) ||
        !Number.isFinite(fecha.getTime()) || fecha.getTime() > Date.now()) {
      this.acuse.set('');
      this.error.set('Revisa el origen, el UID, el tipo y la fecha de recolección.');
      this.muestra.markAllAsTouched();
      return;
    }
    const uidEsperado = this.muestraUid;
    const vinculo = esFolio ? { folio: referencia } : { origenUid: referencia };
    this.enviar(csrf => this.api.registrarMuestra({ ...vinculo, uid: uidEsperado, origen, tipo, fecha: fecha.toISOString() }, csrf), uid => {
      if (uid.toLowerCase() !== uidEsperado.toLowerCase()) return false;
      this.analisis.controls.uid.setValue(uid);
      this.muestra.reset();
      this.muestraUid = crypto.randomUUID();
      this.acuse.set(`Muestra registrada. UID: ${uid}`);
      return true;
    });
  }

  protected guardarResultado(): void {
    if (this.procesando()) return;
    const { uid, prueba, resultado, valor, final, sustituyeUid, motivo } = this.analisis.getRawValue();
    if (this.analisis.invalid || Boolean(sustituyeUid) !== Boolean(motivo.trim())) {
      this.acuse.set('');
      this.error.set('Revisa la muestra y los códigos. Para corregir, indica el UID anterior y el motivo.');
      this.analisis.markAllAsTouched();
      return;
    }
    this.enviar(csrf => this.api.registrarResultado(uid, { prueba, resultado, valor: valor.trim() || null,
      final, sustituyeUid: sustituyeUid || null, motivo: motivo.trim() || null }, csrf), resultadoUid => {
      this.analisis.reset({ uid });
      this.acuse.set(`Resultado registrado. UID: ${resultadoUid}`);
      return true;
    });
  }

  private enviar(peticion: (csrf: string) => Observable<{ uid: string }>, confirmar: (uid: string) => boolean): void {
    const cuenta = this.sesion.estado();
    if (!esCuenta(cuenta) || !cuenta.capacidades.includes('registrar-laboratorio')) return;
    this.error.set('');
    this.acuse.set('');
    this.procesando.set(true);
    peticion(cuenta.tokenCsrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: respuesta => {
        this.procesando.set(false);
        if (typeof respuesta?.uid !== 'string' || !UID.test(respuesta.uid) || !confirmar(respuesta.uid)) {
          this.error.set('La API no confirmó el registro. Verifica su estado antes de repetir.');
        }
      },
      error: (error: unknown) => {
        this.procesando.set(false);
        const estado = error instanceof HttpErrorResponse ? error.status : 0;
        if (estado === 401) this.sesion.invalidar();
        this.error.set(({ 400: 'La API rechazó los datos de laboratorio.', 401: 'Tu sesión venció.',
          403: 'Tu cuenta no tiene permiso de laboratorio.', 404: 'No se encontró el origen o la muestra.',
          409: 'El registro está en conflicto. Comprueba la muestra, el catálogo y el resultado anterior.',
          429: 'Se alcanzó el límite de peticiones. Espera antes de volver a intentar.' } as Record<number, string>)[estado]
          ?? 'La API no confirmó el registro. Verifica su estado antes de repetir.');
      },
    });
  }
}
