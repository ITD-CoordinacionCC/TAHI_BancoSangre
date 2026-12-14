import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { CanActivateFn, Router } from '@angular/router';
import { filter, map, take } from 'rxjs';

export interface CuentaPersonal {
  nombre?: string;
  roles: string[];
  capacidades: string[];
  tokenCsrf: string;
  avisosInventario?: boolean;
}

type Sesion = CuentaPersonal | 'consultando' | 'anonima' | 'indisponible' | null;

export function esCuenta(estado: Sesion): estado is CuentaPersonal {
  return estado !== null && typeof estado === 'object';
}

@Injectable({ providedIn: 'root' })
export class SesionPersonal {
  private readonly http = inject(HttpClient);
  private readonly actual = signal<Sesion>('consultando');
  readonly estado = this.actual.asReadonly();
  readonly resuelta = toObservable(this.actual).pipe(filter(valor => valor !== 'consultando'));

  constructor() {
    this.http.get<CuentaPersonal>('/api/personal/sesion').subscribe({
      next: cuenta => this.actual.set(cuenta),
      error: (error: HttpErrorResponse) => {
        this.actual.set(error.status === 401 ? 'anonima' : error.status === 404 ? null : 'indisponible');
      },
    });
  }

  invalidar(): void {
    this.actual.set('anonima');
  }
}

export function requiereCapacidad(capacidad: string): CanActivateFn {
  return requiereAlgunaCapacidad([capacidad]);
}

export function requiereAlgunaCapacidad(capacidades: string[]): CanActivateFn {
  return () => {
    const sesion = inject(SesionPersonal);
    const router = inject(Router);
    return sesion.resuelta.pipe(
      take(1),
      map(cuenta => (esCuenta(cuenta) && capacidades.some(capacidad => cuenta.capacidades.includes(capacidad))) || router.createUrlTree(['/'])),
    );
  };
}
