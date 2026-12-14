import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { SesionPersonal, esCuenta } from './sesion-personal';

export const UID = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

@Injectable()
export class EstadoOperacionPersonal {
  private readonly sesion = inject(SesionPersonal);
  private readonly ocupado = signal(false);
  private readonly avisoError = signal('');
  private readonly acuse = signal('');
  readonly procesando = this.ocupado.asReadonly();
  readonly error = this.avisoError.asReadonly();
  readonly mensaje = this.acuse.asReadonly();

  puede(capacidad: string): boolean {
    const cuenta = this.sesion.estado();
    return esCuenta(cuenta) && cuenta.capacidades.includes(capacidad);
  }

  csrf(capacidad: string): string | null {
    const cuenta = this.sesion.estado();
    return !this.ocupado() && esCuenta(cuenta) && cuenta.capacidades.includes(capacidad) ? cuenta.tokenCsrf : null;
  }

  iniciar(): void {
    this.avisoError.set('');
    this.acuse.set('');
    this.ocupado.set(true);
  }

  terminar(mensaje = ''): void {
    this.ocupado.set(false);
    this.acuse.set(mensaje);
  }

  rechazar(mensaje: string): void {
    this.acuse.set('');
    this.avisoError.set(mensaje);
  }

  errorDefinitivo(error: unknown): boolean {
    return error instanceof HttpErrorResponse && [400, 401, 403, 404, 409, 429].includes(error.status);
  }

  fallar(error: unknown): void {
    this.terminar();
    const estado = error instanceof HttpErrorResponse ? error.status : 0;
    if (estado === 401) this.sesion.invalidar();
    const mensajes: Record<number, string> = {
      400: 'La API rechazó los datos. Revisa los campos.', 401: 'Tu sesión venció. Vuelve a iniciar sesión.',
      403: 'Tu cuenta no tiene permiso para esta operación.', 404: 'No se encontró el registro.',
      409: 'La operación está en conflicto. Consulta el estado del registro antes de continuar.',
      429: 'Se alcanzó el límite de peticiones. Espera antes de reintentar.',
    };
    this.rechazar(mensajes[estado] ?? 'La API no confirmó la operación. Verifica su estado antes de repetir.');
  }
}
