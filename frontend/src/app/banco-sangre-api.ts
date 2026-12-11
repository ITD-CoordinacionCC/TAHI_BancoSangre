import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

export const COMPONENTES = [
  { codigo: 'ERITROCITOS', nombre: 'Eritrocitos' },
  { codigo: 'PLASMA_FRESCO_CONGELADO', nombre: 'Plasma fresco congelado' },
  { codigo: 'PLAQUETAS', nombre: 'Plaquetas' },
  { codigo: 'CRIOPRECIPITADO', nombre: 'Crioprecipitado' },
] as const;

export const ESTADOS_UNIDAD = [
  { codigo: 'disponible', nombre: 'Disponible' },
  { codigo: 'reservada', nombre: 'Reservada' },
  { codigo: 'bloqueada', nombre: 'Bloqueada' },
  { codigo: 'pendienteLiberacion', nombre: 'Pendiente de liberación' },
  { codigo: 'entregada', nombre: 'Entregada' },
] as const;

export const MODULOS = [
  { codigo: 'urgencias', nombre: 'Urgencias' },
  { codigo: 'quirofano', nombre: 'Quirófano' },
  { codigo: 'piso-hospitalario', nombre: 'Piso hospitalario' },
] as const;

export type Modulo = typeof MODULOS[number]['codigo'];

export interface FiltroInventario {
  componente: string;
  estado: string;
}

export interface UnidadInventario {
  uid: string;
  componente: string;
  estado: string;
  ubicacion?: string | null;
  caducidad?: string | null;
  grupo?: string;
  rh?: string;
}

export interface Inventario {
  conteo: { disponibles: number; reservadas: number; bloqueadas: number };
  unidades: UnidadInventario[];
}

export interface ConsultaSolicitud {
  folio: string;
  modulo: Modulo;
}

export interface Solicitud {
  folio: string;
  folioOriginal?: string;
  estado: string;
  motivo?: string;
  solicitadas: number;
  reservadas: number;
  entregadas: number;
  pendientesDeEntrega: number;
  canceladas: number;
  entregas?: { folioEntrega: string; unidades: string[] }[];
}

export type PrioridadSolicitud = 'NORMAL' | 'URGENTE';

export interface SolicitudEnCola {
  folio: string;
  componente: string;
  prioridad: PrioridadSolicitud;
  recibidaEn: string;
  pendientesDeEntrega: number;
}

export interface RevisionSolicitud {
  operacionUid: string;
  decision: 'ACEPTAR' | 'PEDIR_CORRECCION' | 'RECHAZAR';
  prioridad: PrioridadSolicitud;
  motivo: string;
  triageUid?: string;
}

@Injectable({ providedIn: 'root' })
export class BancoSangreApi {
  private readonly http = inject(HttpClient);

  inventario(filtro: FiltroInventario, personal = false) {
    let params = new HttpParams();
    if (filtro.componente) params = params.set('componente', filtro.componente);
    if (filtro.estado) params = params.set('estado', filtro.estado);
    return this.http.get<Inventario>(personal ? '/api/personal/inventario' : '/api/demo/inventario', { params });
  }

  solicitud(consulta: ConsultaSolicitud) {
    return this.http.get<Solicitud>(`/api/demo/solicitudes/${encodeURIComponent(consulta.folio)}`, {
      headers: { 'X-Servicio-Simulado': consulta.modulo },
    });
  }

  colaSolicitudes() {
    return this.http.get<SolicitudEnCola[]>('/api/personal/solicitudes/pendientes');
  }

  revisarSolicitud(folio: string, revision: RevisionSolicitud, csrf: string) {
    return this.http.post<void>(`/api/personal/solicitudes/${encodeURIComponent(folio)}/revision`, revision, {
      headers: { 'X-BS-CSRF': csrf },
    });
  }
}

export function describirError(error: unknown, recurso: 'inventario' | 'solicitud'): string {
  const estado = error instanceof HttpErrorResponse ? error.status : -1;
  if (recurso === 'solicitud' && estado === 404) return 'No se encontró el folio para el módulo seleccionado.';
  if (estado === 400) return 'La API rechazó los datos de la consulta.';
  if (estado === 401 || estado === 403) return 'No tienes acceso a esta consulta.';
  if (estado === 429) return 'Se alcanzó el límite de consultas. Espera un momento e inténtalo de nuevo.';
  return `No se pudo consultar ${recurso === 'inventario' ? 'el inventario' : 'la solicitud'}.`;
}
