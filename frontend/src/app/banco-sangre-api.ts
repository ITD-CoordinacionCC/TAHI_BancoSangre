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

export interface ExistenciaAlmacen {
  estado: number | string;
  disponibles?: number | null;
  unidadMedida?: string | null;
}

export interface AlertaCaducidad {
  unidadUid: string;
  componente: string;
  estado: string;
  caducidadUtc: string;
}

export interface TrazabilidadUnidad {
  unidadUid: string;
  donacionUid: string | null;
  estado: string;
  movimientos: { tipo: string; fechaUtc: string; responsableUid: string; origenUid: string | null; destinoUid: string; motivo: string | null }[];
  destinos: { entregaUid: string; folio: string; destino: string | null; fechaUtc: string }[];
}

export interface EquipoRefrigeracion {
  equipoUid: string; nombre: string; estado: string; respaldo: string;
  mantenimientos: { tipo: string; resultado: string; programadoUtc: string | null; realizadoUtc: string | null; notas: string | null }[];
}
export interface TemperaturaEquipo {
  equipoUid: string; estado: string; enRango: boolean | null;
  lectura: { medidaUtc: string; celsius: number; origen: string } | null;
}
export interface NuevaLecturaTemperatura { eventoUid: string; medidaUtc: string; celsius: number; origen: string }
export interface DemandaComponente { componente: string; solicitadas: number; entregadas: number; pendientes: number }
export interface ConsumoModulo { modulo: string; entregadas: number; devueltasRecibidas: number; transfundidas: number }
export interface EntregaSuministro { folioEntrega: string; folioSolicitud: string; unidades: string[] }
export interface ConciliacionInventario { operacionUid: string; ubicacionUid: string; faltantes: string[]; sobrantes: string[] }
export interface IncidenciaConservacion { uid: string; equipoUid: string; tipo: string; descripcion: string; unidades: string[] }
export interface LiberacionUrgente {
  uid: string;
  folioSolicitud: string;
  estado: string;
  motivo: string;
  unidades: string[];
  folioEntrega?: string | null;
  versionReglas?: string | null;
  unidadesConCrucePendiente?: string[] | null;
}

export interface DevolucionPersonal {
  uid: string;
  folioEntrega: string;
  unidadUid: string;
  estado: string;
  motivo: string;
  condicionObservada: string | null;
  codigoResolucion?: string | null;
  motivoResolucion?: string | null;
}

export interface ComponenteProcesado {
  numero: string;
  componente: string;
  variante: string;
  versionPolitica: string;
  ubicacionUid: string;
  caducidad: string;
}

export interface DonadorDemo { uid: string; referencia: string; nombre: string }
export interface HistorialDonadorDemo { donador: DonadorDemo; eventos: { tipo: string; fecha: string; detalle: string; uid?: string | null; codigo?: string | null }[] }
export interface PartidaAlmacen { clave: string; cantidad: number; unidadBase: string }
export interface BorradorAlmacen { areaSolicitanteId: string; prioridad: 'NORMAL' | 'URGENTE'; partidas: PartidaAlmacen[] }
export interface AcuseAlmacen { borradorId: string; estado: number | string; almacenId: string | null; folio: string | null }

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

  consultarInsumo(clave: string) {
    return this.http.get<ExistenciaAlmacen>(`/api/personal/almacen/insumos/${encodeURIComponent(clave)}`);
  }

  alertasCaducidad(horas: number) {
    return this.http.get<AlertaCaducidad[]>('/api/personal/inventario/alertas-caducidad', {
      params: { horas },
    });
  }

  trazabilidadUnidad(uid: string) {
    return this.http.get<TrazabilidadUnidad>(`/api/personal/inventario/unidades/${encodeURIComponent(uid)}/trazabilidad`);
  }

  equipoRefrigeracion(uid: string) {
    return this.http.get<EquipoRefrigeracion>(`/api/personal/refrigeracion/equipos/${encodeURIComponent(uid)}`);
  }

  temperaturaEquipo(uid: string) {
    return this.http.get<TemperaturaEquipo>(`/api/personal/refrigeracion/equipos/${encodeURIComponent(uid)}/temperatura`);
  }

  registrarTemperatura(uid: string, lectura: NuevaLecturaTemperatura, csrf: string) {
    return this.http.post<void>(`/api/personal/refrigeracion/equipos/${encodeURIComponent(uid)}/lecturas`, lectura,
      { headers: { 'X-BS-CSRF': csrf } });
  }

  reporteDemanda(desde: string, hasta: string) {
    return this.http.get<DemandaComponente[]>('/api/personal/reportes/demanda', { params: { desde, hasta } });
  }

  reporteConsumo(desde: string, hasta: string) {
    return this.http.get<ConsumoModulo[]>('/api/personal/reportes/consumo', { params: { desde, hasta } });
  }

  reservarUnidad(folio: string, uid: string, csrf: string) {
    return this.http.post<Solicitud>(`/api/personal/solicitudes/${encodeURIComponent(folio)}/reservas/${encodeURIComponent(uid)}`, null,
      { headers: { 'X-BS-CSRF': csrf } });
  }

  cerrarReserva(folio: string, uid: string, csrf: string) {
    return this.http.delete<Solicitud>(`/api/personal/solicitudes/${encodeURIComponent(folio)}/reservas/${encodeURIComponent(uid)}`,
      { headers: { 'X-BS-CSRF': csrf } });
  }

  entregarUnidades(folio: string, uidOperacionOrigen: string, unidades: string[], csrf: string) {
    return this.http.post<EntregaSuministro>(`/api/personal/solicitudes/${encodeURIComponent(folio)}/entregas`,
      { uidOperacionOrigen, unidades }, { headers: { 'X-BS-CSRF': csrf } });
  }

  trasladarUnidad(uid: string, datos: { origenUid: string; destinoUid: string; operacionUid: string; motivo: string }, csrf: string) {
    return this.http.post<void>(`/api/personal/inventario/unidades/${encodeURIComponent(uid)}/traslados`, datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  darBajaUnidad(uid: string, datos: { operacionUid: string; motivo: string; destino: string }, csrf: string) {
    return this.http.post<void>(`/api/personal/inventario/unidades/${encodeURIComponent(uid)}/baja`, datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  conciliarUbicacion(uid: string, datos: { operacionUid: string; unidadesObservadas: string[]; motivo: string }, csrf: string) {
    return this.http.post<ConciliacionInventario>(`/api/personal/inventario/ubicaciones/${encodeURIComponent(uid)}/conciliaciones`, datos,
      { headers: { 'X-BS-CSRF': csrf } });
  }

  registrarIncidencia(datos: IncidenciaConservacion, csrf: string) {
    return this.http.post<void>('/api/personal/inventario/incidencias-conservacion', datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  confirmarRespaldo(uid: string, datos: { operacionUid: string; resultado: string; equipoRecuperado: boolean; evidencia: string }, csrf: string) {
    return this.http.post<void>(`/api/personal/inventario/incidencias-conservacion/${encodeURIComponent(uid)}/confirmacion-respaldo`, datos,
      { headers: { 'X-BS-CSRF': csrf } });
  }

  resolverUnidadIncidencia(incidencia: string, unidad: string, datos: { operacionUid: string; disposicion: string; evidencia: string }, csrf: string) {
    return this.http.post<void>(`/api/personal/inventario/incidencias-conservacion/${encodeURIComponent(incidencia)}/unidades/${encodeURIComponent(unidad)}/resolucion`, datos,
      { headers: { 'X-BS-CSRF': csrf } });
  }

  reporteDonadores(desde: string, hasta: string) {
    return this.http.get<{ donadoresUnicos: number; evaluaciones: number; donaciones: number }>(
      '/api/personal/reportes/donadores', { params: { desde, hasta } });
  }

  consultarDevolucion(uid: string) {
    return this.http.get<DevolucionPersonal>(`/api/personal/devoluciones/${encodeURIComponent(uid)}`);
  }

  recibirDevolucion(uid: string, operacionUid: string, condicion: string, csrf: string) {
    return this.http.post<{ uid: string; estado: string }>(`/api/personal/devoluciones/${encodeURIComponent(uid)}/recepcion`,
      { operacionUid, condicion }, { headers: { 'X-BS-CSRF': csrf } });
  }

  resolverDevolucion(uid: string, datos: { operacionUid: string; disposicion: string; motivo: string; evidencia: string | null }, csrf: string) {
    return this.http.post<DevolucionPersonal>(`/api/personal/devoluciones/${encodeURIComponent(uid)}/resolucion`,
      datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  solicitarLiberacionUrgente(folio: string, datos: { operacionUid: string; motivo: string; unidades: string[] }, csrf: string) {
    return this.http.post<LiberacionUrgente>(`/api/personal/solicitudes/${encodeURIComponent(folio)}/liberaciones-anticipadas`,
      datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  consultarLiberacionUrgente(uid: string) {
    return this.http.get<LiberacionUrgente>(`/api/personal/liberaciones-anticipadas/${encodeURIComponent(uid)}`);
  }

  autorizarLiberacionUrgente(uid: string, csrf: string) {
    return this.http.post<LiberacionUrgente>(`/api/personal/liberaciones-anticipadas/${encodeURIComponent(uid)}/autorizacion`,
      null, { headers: { 'X-BS-CSRF': csrf } });
  }

  seguirEvento(uid: string, datos: { hallazgos: string; acciones: string; pendiente: boolean; unidades: string[] }, csrf: string) {
    return this.http.post<{ uid: string }>(`/api/personal/hemovigilancia/reportes/${encodeURIComponent(uid)}/seguimientos`,
      datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  cerrarEvento(uid: string, resolucion: string, csrf: string) {
    return this.http.post<void>(`/api/personal/hemovigilancia/reportes/${encodeURIComponent(uid)}/cierre`,
      { resolucion }, { headers: { 'X-BS-CSRF': csrf } });
  }

  ingresarUnidad(datos: ComponenteProcesado & { uid: string; donacionUid: string }, csrf: string) {
    return this.http.post<UnidadInventario>('/api/personal/inventario/ingresos', datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  procesarComponente(uid: string, datos: ComponenteProcesado, csrf: string) {
    return this.http.post<{ uid: string }>(`/api/personal/inventario/unidades/${encodeURIComponent(uid)}/componentes`,
      datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  bloquearComponente(uid: string, codigo: string, motivo: string, csrf: string) {
    return this.http.post<{ solicitudesAfectadas: string[] }>(`/api/personal/inventario/unidades/${encodeURIComponent(uid)}/bloqueos`,
      { codigo, motivo }, { headers: { 'X-BS-CSRF': csrf } });
  }

  registrarRevisionLiberacion(unidad: string, revision: string, datos: { resultadoAboUid: string; resultadoRhUid: string;
    validaHasta: string; referencia: string }, csrf: string) {
    return this.http.put<{ uid: string }>(`/api/personal/inventario/unidades/${encodeURIComponent(unidad)}/revisiones-liberacion/${encodeURIComponent(revision)}`,
      datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  liberarComponente(uid: string, revisionUid: string, csrf: string) {
    return this.http.post<void>(`/api/personal/inventario/unidades/${encodeURIComponent(uid)}/liberacion`,
      { revisionUid }, { headers: { 'X-BS-CSRF': csrf } });
  }

  registrarMuestra(datos: { uid: string; origen: string; origenUid?: string; folio?: string; tipo: string; fecha: string }, csrf: string) {
    return this.http.post<{ uid: string }>('/api/personal/laboratorio/muestras', datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  registrarResultado(uid: string, datos: { prueba: string; resultado: string; valor: string | null; final: boolean;
    sustituyeUid: string | null; motivo: string | null }, csrf: string) {
    return this.http.post<{ uid: string }>(`/api/personal/laboratorio/muestras/${encodeURIComponent(uid)}/resultados`,
      datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  registrarDonador(referencia: string, nombre: string, csrf: string) {
    return this.http.post<DonadorDemo>('/api/personal/donadores', { referencia, nombre }, { headers: { 'X-BS-CSRF': csrf } });
  }

  historialDonador(uid: string) {
    return this.http.get<HistorialDonadorDemo>(`/api/personal/donadores/${encodeURIComponent(uid)}/historial`);
  }

  evaluarDonador(uid: string, decision: string, motivo: string | null, csrf: string) {
    return this.http.post<{ evaluacionUid: string }>(`/api/personal/donadores/${encodeURIComponent(uid)}/evaluaciones`,
      { decision, motivo }, { headers: { 'X-BS-CSRF': csrf } });
  }

  registrarExtraccion(uid: string, datos: { evaluacionUid: string; resultado: string; inicio: string; fin: string;
    incidencia: string | null; destino: string | null }, csrf: string) {
    return this.http.post<{ extraccionUid: string }>(`/api/personal/donadores/${encodeURIComponent(uid)}/extracciones`,
      datos, { headers: { 'X-BS-CSRF': csrf } });
  }

  registrarCruce(folio: string, unidad: string, uidMuestra: string, compatible: boolean, csrf: string) {
    return this.http.post<void>(`/api/personal/solicitudes/${encodeURIComponent(folio)}/unidades/${encodeURIComponent(unidad)}/cruce`,
      { uidMuestra, compatible }, { headers: { 'X-BS-CSRF': csrf } });
  }

  registrarDonadorDemo(referencia: string, nombre: string) {
    return this.http.post<DonadorDemo>('/api/demo/donadores', { referencia, nombre });
  }

  historialDonadorDemo(uid: string) {
    return this.http.get<HistorialDonadorDemo>(`/api/demo/donadores/${encodeURIComponent(uid)}/historial`);
  }

  evaluarDonadorDemo(uid: string, decision: string, motivo: string | null) {
    return this.http.post<{ evaluacionUid: string }>(`/api/demo/donadores/${encodeURIComponent(uid)}/evaluaciones`, { decision, motivo });
  }

  registrarExtraccionDemo(uid: string, datos: { evaluacionUid: string; resultado: string; inicio: string; fin: string; incidencia: string | null; destino: string | null }) {
    return this.http.post<{ extraccionUid: string }>(`/api/demo/donadores/${encodeURIComponent(uid)}/extracciones`, datos);
  }

  registrarMuestraDemo(uid: string, donacionUid: string, fecha: string) {
    return this.http.post<{ uid: string }>('/api/demo/laboratorio/muestras',
      { uid, origen: 'donacion', origenUid: donacionUid, tipo: 'DEMO', fecha },
      { headers: { 'X-Servicio-Simulado': 'banco-sangre' } });
  }

  registrarResultadoDemo(uid: string, prueba: string, resultado: string) {
    return this.http.post<{ uid: string }>(`/api/demo/laboratorio/muestras/${encodeURIComponent(uid)}/resultados`,
      { prueba, resultado, valor: null, final: true, sustituyeUid: null, motivo: null },
      { headers: { 'X-Servicio-Simulado': 'banco-sangre' } });
  }

  guardarBorradorAlmacen(uid: string, borrador: BorradorAlmacen, csrf: string) {
    return this.http.put<{ borradorId: string }>(`/api/personal/almacen/borradores/${encodeURIComponent(uid)}`, borrador,
      { headers: { 'X-BS-CSRF': csrf } });
  }

  confirmarBorradorAlmacen(uid: string, csrf: string) {
    return this.http.post<AcuseAlmacen>(`/api/personal/almacen/borradores/${encodeURIComponent(uid)}/confirmacion`, null,
      { headers: { 'X-BS-CSRF': csrf } });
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
