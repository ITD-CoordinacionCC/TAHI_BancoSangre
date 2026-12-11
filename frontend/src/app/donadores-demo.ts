import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { BancoSangreApi, DonadorDemo, HistorialDonadorDemo } from './banco-sangre-api';

const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
@Component({ selector: 'app-donadores-demo', imports: [DatePipe, ReactiveFormsModule], templateUrl: './donadores-demo.html' })
export class DonadoresDemo {
  private readonly api = inject(BancoSangreApi);
  private readonly vida = inject(DestroyRef);
  protected readonly registro = new FormGroup({ referencia: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(64)] }),
    nombre: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(100)] }) });
  protected readonly consulta = new FormGroup({ uid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }) });
  protected readonly procesando = signal(false);
  protected readonly error = signal('');
  protected readonly registrado = signal<DonadorDemo | null>(null);
  protected readonly historial = signal<HistorialDonadorDemo | null>(null);

  protected guardar(): void {
    if (this.procesando()) return;
    const d = this.registro.getRawValue();
    this.error.set(''); this.registrado.set(null);
    if (this.registro.invalid || !d.referencia.trim() || !d.nombre.trim()) {
      this.registro.markAllAsTouched(); this.error.set('Indica una referencia y un nombre ficticios.'); return;
    }
    this.procesando.set(true);
    this.api.registrarDonadorDemo(d.referencia.trim(), d.nombre.trim()).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: donador => { this.procesando.set(false); this.registrado.set(donador); this.consulta.controls.uid.setValue(donador.uid); },
      error: error => this.mostrarError(error),
    });
  }
  protected consultar(): void {
    if (this.procesando()) return;
    const campo = this.consulta.controls.uid; campo.setValue(campo.value.trim());
    this.error.set(''); this.historial.set(null);
    if (this.consulta.invalid) { campo.markAsTouched(); this.error.set('Indica un UID de donador válido.'); return; }
    this.procesando.set(true);
    this.api.historialDonadorDemo(campo.value).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: historial => { this.procesando.set(false); this.historial.set(historial); },
      error: error => this.mostrarError(error),
    });
  }
  private mostrarError(error: unknown): void {
    this.procesando.set(false); const codigo = error instanceof HttpErrorResponse ? error.status : 0;
    if (codigo === 404) this.error.set('No se encontró el donador de prueba.');
    else if (codigo === 409) this.error.set('Esa referencia ya está asociada a otro nombre.');
    else if (codigo === 400) this.error.set('La API rechazó los datos. Revísalos e inténtalo de nuevo.');
    else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera e inténtalo de nuevo.');
    else this.error.set('No se pudo completar la operación de demostración.');
  }
}
