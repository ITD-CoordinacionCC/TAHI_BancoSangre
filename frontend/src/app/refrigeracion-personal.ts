import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { BancoSangreApi, EquipoRefrigeracion, TemperaturaEquipo } from './banco-sangre-api';
import { SesionPersonal, esCuenta } from './sesion-personal';

const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
@Component({ selector: 'app-refrigeracion-personal', imports: [DatePipe, ReactiveFormsModule], templateUrl: './refrigeracion-personal.html' })
export class RefrigeracionPersonal {
  private readonly api = inject(BancoSangreApi);
  private readonly sesion = inject(SesionPersonal);
  private readonly vida = inject(DestroyRef);
  protected readonly formulario = new FormGroup({ uid: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }) });
  protected readonly consultando = signal(false);
  protected readonly detalle = signal<{ equipo: EquipoRefrigeracion; temperatura: TemperaturaEquipo } | null>(null);
  protected readonly error = signal('');
  protected readonly mensaje = signal('');
  protected readonly guardando = signal(false);
  protected readonly puedeOperar = computed(() => { const cuenta = this.sesion.estado(); return esCuenta(cuenta) && cuenta.capacidades.includes('operar-inventario'); });
  protected readonly lectura = new FormGroup({
    eventoUid: new FormControl(crypto.randomUUID(), { nonNullable: true, validators: [Validators.required, Validators.pattern(UID)] }),
    medida: new FormControl('', { nonNullable: true, validators: Validators.required }),
    celsius: new FormControl<number | null>(null, [Validators.required, Validators.min(-9999.99), Validators.max(9999.99)]),
    origen: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(40), Validators.pattern(/^[A-Za-z0-9_-]+$/)] }),
  });

  protected consultar(): void {
    if (this.consultando()) return;
    const campo = this.formulario.controls.uid;
    campo.setValue(campo.value.trim());
    this.error.set(''); this.mensaje.set(''); this.detalle.set(null);
    if (this.formulario.invalid) { campo.markAsTouched(); this.error.set('Escribe un UID de equipo válido.'); return; }
    this.consultando.set(true);
    forkJoin({ equipo: this.api.equipoRefrigeracion(campo.value), temperatura: this.api.temperaturaEquipo(campo.value) })
      .pipe(takeUntilDestroyed(this.vida)).subscribe({
        next: detalle => { this.consultando.set(false); this.detalle.set(detalle); },
        error: (error: unknown) => {
          this.consultando.set(false);
          const codigo = error instanceof HttpErrorResponse ? error.status : 0;
          if (codigo === 401) { this.sesion.invalidar(); this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.'); }
          else if (codigo === 403) this.error.set('Tu cuenta no tiene permiso para consultar refrigeración.');
          else if (codigo === 404) this.error.set('No se encontró el equipo.');
          else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera un momento y vuelve a intentarlo.');
          else this.error.set('No se pudo consultar el equipo. Inténtalo más tarde.');
        },
      });
  }

  protected guardarLectura(): void {
    const cuenta = this.sesion.estado();
    const equipo = this.detalle()?.equipo.equipoUid;
    if (!esCuenta(cuenta) || !this.puedeOperar() || !equipo || this.guardando()) return;
    this.error.set(''); this.mensaje.set('');
    const datos = this.lectura.getRawValue();
    const fecha = new Date(datos.medida);
    if (this.lectura.invalid || !Number.isFinite(fecha.getTime()) || fecha.getTime() > Date.now() || datos.celsius === null ||
        !Number.isFinite(datos.celsius) || Math.abs(datos.celsius * 100 - Math.round(datos.celsius * 100)) > 1e-7) {
      this.lectura.markAllAsTouched(); this.error.set('Indica un UID válido, fecha no futura, temperatura con hasta dos decimales y origen válido.'); return;
    }
    const medidaUtc = fecha.toISOString();
    const origen = datos.origen.toUpperCase();
    const lectura = { eventoUid: datos.eventoUid, medidaUtc, celsius: datos.celsius, origen };
    this.guardando.set(true);
    this.api.registrarTemperatura(equipo, lectura, cuenta.tokenCsrf).pipe(takeUntilDestroyed(this.vida)).subscribe({
      next: () => { this.guardando.set(false); this.consultar(); this.mensaje.set('Lectura registrada.'); },
      error: (error: unknown) => {
        this.guardando.set(false);
        const codigo = error instanceof HttpErrorResponse ? error.status : 0;
        if (codigo === 401) { this.sesion.invalidar(); this.error.set('Tu sesión venció. Vuelve a iniciar sesión con Seguridad.'); }
        else if (codigo === 403) this.error.set('Tu cuenta no tiene permiso para registrar lecturas.');
        else if (codigo === 409) this.error.set('La lectura presenta un conflicto. Revisa el equipo antes de continuar.');
        else if (codigo === 400) this.error.set('La API rechazó los datos de la lectura.');
        else if (codigo === 429) this.error.set('Se alcanzó el límite de peticiones. Espera un momento y vuelve a intentarlo.');
        else this.error.set('No se pudo confirmar la lectura. Para reintentar conserva los mismos datos.');
      },
    });
  }

  protected nuevaLectura(): void {
    if (this.guardando() || this.consultando()) return;
    this.lectura.controls.eventoUid.setValue(crypto.randomUUID());
    this.error.set(''); this.mensaje.set('');
  }

  protected estadoTemperatura(estado: string): string {
    const estados: Record<string, string> = { SIN_LECTURA: 'Sin lectura', DESACTUALIZADA: 'Lectura desactualizada',
      SIN_RANGO_CONFIGURADO: 'Sin rango configurado', EN_RANGO: 'En rango', FUERA_DE_RANGO: 'Fuera de rango' };
    return estados[estado] ?? estado;
  }
}
