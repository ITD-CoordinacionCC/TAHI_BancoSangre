import { isDevMode } from '@angular/core';
import { Routes } from '@angular/router';
import { requiereAlgunaCapacidad, requiereCapacidad } from './sesion-personal';

const demostracion: Routes = isDevMode() ? [
  { path: 'inventario', loadComponent: () => import('./inventario-demo').then(m => m.InventarioDemo) },
  { path: 'solicitudes', loadComponent: () => import('./seguimiento-solicitudes').then(m => m.SeguimientoSolicitudes) },
  { path: 'donadores', loadComponent: () => import('./donadores-demo').then(m => m.DonadoresDemo) },
] : [];

export const routes: Routes = [
  { path: 'personal/inventario', data: { personal: true }, canActivate: [requiereCapacidad('consulta-inventario')],
    loadComponent: () => import('./inventario-demo').then(m => m.InventarioDemo) },
  { path: 'personal/unidades-listas', data: { personal: true, unidadesListas: true }, canActivate: [requiereCapacidad('consulta-inventario')],
    loadComponent: () => import('./inventario-demo').then(m => m.InventarioDemo) },
  { path: 'personal/caducidad', canActivate: [requiereCapacidad('consulta-inventario')],
    loadComponent: () => import('./alertas-caducidad').then(m => m.AlertasCaducidad) },
  { path: 'personal/refrigeracion', canActivate: [requiereCapacidad('consulta-inventario')],
    loadComponent: () => import('./refrigeracion-personal').then(m => m.RefrigeracionPersonal) },
  { path: 'personal/solicitudes', canActivate: [requiereCapacidad('trazabilidad')],
    loadComponent: () => import('./solicitudes-personal').then(m => m.SolicitudesPersonal) },
  { path: 'personal/trazabilidad', canActivate: [requiereCapacidad('trazabilidad')],
    loadComponent: () => import('./trazabilidad-unidad').then(m => m.TrazabilidadUnidad) },
  { path: 'personal/reportes', canActivate: [requiereCapacidad('reportes')],
    loadComponent: () => import('./reportes-personal').then(m => m.ReportesPersonal) },
  { path: 'personal/urgencias', canActivate: [requiereAlgunaCapacidad(['solicitar-liberacion-urgente', 'autorizar-liberacion-urgente'])],
    loadComponent: () => import('./liberacion-urgente-personal').then(m => m.LiberacionUrgentePersonal) },
  { path: 'personal/operaciones-clinicas', canActivate: [requiereAlgunaCapacidad(['recibir-devoluciones', 'resolver-devoluciones', 'hemovigilancia'])],
    loadComponent: () => import('./operaciones-clinicas-personal').then(m => m.OperacionesClinicasPersonal) },
  { path: 'personal/procesamiento', canActivate: [requiereAlgunaCapacidad(['operar-inventario', 'revision-clinica', 'registrar-revision-liberacion'])],
    loadComponent: () => import('./procesamiento-personal').then(m => m.ProcesamientoPersonal) },
  { path: 'personal/laboratorio', canActivate: [requiereCapacidad('registrar-laboratorio')],
    loadComponent: () => import('./laboratorio-personal').then(m => m.LaboratorioPersonal) },
  { path: 'personal/donadores', data: { personal: true }, canActivate: [requiereAlgunaCapacidad(['gestion-donadores', 'evaluar-donador'])],
    loadComponent: () => import('./donadores-demo').then(m => m.DonadoresDemo) },
  { path: 'personal/suministro', canActivate: [requiereAlgunaCapacidad(['despacho', 'registrar-cruce'])],
    loadComponent: () => import('./suministro-personal').then(m => m.SuministroPersonal) },
  { path: 'personal/operacion-inventario', canActivate: [requiereCapacidad('operar-inventario')],
    loadComponent: () => import('./operacion-inventario').then(m => m.OperacionInventario) },
  { path: 'personal/incidencias', canActivate: [requiereAlgunaCapacidad(['operar-inventario', 'revision-clinica'])],
    loadComponent: () => import('./incidencias-personal').then(m => m.IncidenciasPersonal) },
  { path: 'personal/almacen', canActivate: [requiereCapacidad('consultar-almacen')],
    loadComponent: () => import('./almacen-personal').then(m => m.AlmacenPersonal) },
  { path: 'personal/requisiciones', canActivate: [requiereAlgunaCapacidad(['preparar-requisicion', 'confirmar-requisicion'])],
    loadComponent: () => import('./requisiciones-personal').then(m => m.RequisicionesPersonal) },
  ...demostracion,
  { path: '**', children: [] },
];
