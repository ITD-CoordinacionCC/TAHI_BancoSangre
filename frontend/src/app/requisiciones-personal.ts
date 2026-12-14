import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { BancoSangreApi, PartidaAlmacen } from './banco-sangre-api';
import { SesionPersonal, esCuenta } from './sesion-personal';

const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const CODIGO = /^[A-Za-z0-9_-]+$/;

@Component({ selector: 'app-requisiciones-personal', imports: [ReactiveFormsModule], templateUrl: './requisiciones-personal.html' })
export class RequisicionesPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  protected readonly puedePreparar = computed(() => { const cuenta = this.sesion.estado(); return esCuenta(cuenta) && cuenta.capacidades.includes('preparar-requisicion'); });
  protected readonly puedeConfirmar = computed(() => { const cuenta = this.sesion.estado(); return esCuenta(cuenta) && cuenta.capacidades.includes('confirmar-requisicion'); });
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly mensaje = signal('');
  protected readonly form = new FormGroup({
    borradorUid: new FormControl<string>(crypto.randomUUID(), { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    area: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    prioridad: new FormControl<'NORMAL' | 'URGENTE'>('NORMAL', { nonNullable: true }),
    partidas: new FormArray([this.crearPartida()]),
  });
  protected readonly confirmacion = new FormGroup({ uid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }) });

  private crearPartida() {
    return new FormGroup({
      clave: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(30), Validators.pattern(CODIGO)] }),
      cantidad: new FormControl<number | null>(1, [Validators.required, Validators.min(1), Validators.max(2147483647), Validators.pattern(/^[0-9]+$/)]),
      unidadBase: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(20), Validators.pattern(CODIGO)] }),
    });
  }
  protected agregar(): void { if (!this.enviando() && this.form.controls.partidas.length < 50) this.form.controls.partidas.push(this.crearPartida()); }
  protected quitar(indice: number): void { if (!this.enviando() && this.form.controls.partidas.length > 1) this.form.controls.partidas.removeAt(indice); }
  protected nuevo(): void {
    if (this.enviando()) return;
    this.form.controls.partidas.clear(); this.form.controls.partidas.push(this.crearPartida());
    this.form.reset({ borradorUid: crypto.randomUUID(), area: '', prioridad: 'NORMAL', partidas: [{ clave: '', cantidad: 1, unidadBase: '' }] });
    this.error.set(''); this.mensaje.set('');
  }

  protected guardar(): void {
    const cuenta = this.sesion.estado();
    if (!esCuenta(cuenta) || !this.puedePreparar() || this.enviando()) return;
    this.error.set(''); this.mensaje.set('');
    this.form.controls.borradorUid.setValue(this.form.controls.borradorUid.value.trim());
    this.form.controls.area.setValue(this.form.controls.area.value.trim());
    const datos = this.form.getRawValue();
    const partidas: PartidaAlmacen[] = datos.partidas.map(p => ({ clave: p.clave.trim().toUpperCase(), cantidad: p.cantidad ?? 0, unidadBase: p.unidadBase.trim().toUpperCase() }));
    if (this.form.invalid || partidas.some(p => !Number.isSafeInteger(p.cantidad)) || new Set(partidas.map(p => p.clave)).size !== partidas.length) {
      this.form.markAllAsTouched(); this.error.set('Revisa los UID del borrador y del área, las claves y unidades; indica cantidades enteras positivas y no repitas claves.'); return;
    }
    this.enviando.set(true);
    this.api.guardarBorradorAlmacen(datos.borradorUid, { areaSolicitanteId: datos.area, prioridad: datos.prioridad, partidas }, cuenta.tokenCsrf)
      .pipe(takeUntilDestroyed(this.vida)).subscribe({
        next: respuesta => { this.enviando.set(false);
          if (typeof respuesta?.borradorId !== 'string' || respuesta.borradorId.toLowerCase() !== datos.borradorUid.toLowerCase()) {
            this.error.set('La respuesta no identifica el borrador enviado. Conserva el UID y verifica su estado antes de continuar.'); return;
          }
          this.confirmacion.controls.uid.setValue(respuesta.borradorId);
          this.mensaje.set(`Borrador guardado: ${respuesta.borradorId}. Comparte este UID con quien tenga permiso para confirmarlo.`); },
        error: error => { this.enviando.set(false); this.mostrarError(error); },
      });
  }

  protected confirmar(): void {
    const cuenta = this.sesion.estado();
    if (!esCuenta(cuenta) || !this.puedeConfirmar() || this.enviando()) return;
    const campo = this.confirmacion.controls.uid; campo.setValue(campo.value.trim());
    this.error.set(''); this.mensaje.set('');
    if (this.confirmacion.invalid) { campo.markAsTouched(); this.error.set('Escribe un UID de borrador válido.'); return; }
    const borradorUid = campo.value;
    this.enviando.set(true);
    this.api.confirmarBorradorAlmacen(borradorUid, cuenta.tokenCsrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: acuse => {
        this.enviando.set(false);
        if (typeof acuse?.borradorId !== 'string' || acuse.borradorId.toLowerCase() !== borradorUid.toLowerCase()) {
          this.error.set('La respuesta no identifica el borrador enviado. Conserva el UID y verifica su estado antes de continuar.'); return;
        }
        if ((acuse.estado === 1 || acuse.estado === 'Registrada' || acuse.estado === 'registrada') && typeof acuse.folio === 'string' && acuse.folio.trim())
          this.mensaje.set(`Almacén registró la requisición. Folio: ${acuse.folio}.`);
        else if (acuse.estado === 0 || acuse.estado === 'PendienteConfirmacion' || acuse.estado === 'pendienteConfirmacion')
          this.mensaje.set(`La confirmación sigue pendiente. Conserva el UID ${borradorUid} para reintentar con el mismo borrador o consultar al responsable.`);
        else this.error.set('La respuesta no contiene un acuse confirmado. Conserva el UID y consulta al responsable antes de continuar.');
      },
      error: error => { this.enviando.set(false); this.mostrarError(error); },
    });
  }

  private mostrarError(error: unknown): void {
    const codigo = error instanceof HttpErrorResponse ? error.status : 0;
    if (codigo === 401) { this.sesion.invalidar(); this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.'); }
    else if (codigo === 403) this.error.set('Tu cuenta no tiene permiso para esta operación.');
    else if (codigo === 409) this.error.set('La requisición presenta un conflicto o requiere revisión. Conserva el UID y consulta al responsable.');
    else if (codigo === 404) this.error.set('El borrador no se encontró o la operación no está habilitada.');
    else if (codigo === 400) this.error.set('La API rechazó los datos o la sesión necesita renovarse. Revisa los datos antes de continuar.');
    else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera un momento e inténtalo de nuevo.');
    else this.error.set('No se pudo completar la operación. Conserva el UID del borrador antes de volver a intentarlo.');
  }
}
