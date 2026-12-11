import { isDevMode } from '@angular/core';
import { Routes } from '@angular/router';
import { requiereCapacidad } from './sesion-personal';

const demostracion: Routes = isDevMode() ? [
  { path: 'inventario', loadComponent: () => import('./inventario-demo').then(m => m.InventarioDemo) },
  { path: 'solicitudes', loadComponent: () => import('./seguimiento-solicitudes').then(m => m.SeguimientoSolicitudes) },
] : [];

export const routes: Routes = [
  { path: 'personal/inventario', data: { personal: true }, canActivate: [requiereCapacidad('consulta-inventario')],
    loadComponent: () => import('./inventario-demo').then(m => m.InventarioDemo) },
  { path: 'personal/solicitudes', canActivate: [requiereCapacidad('trazabilidad')],
    loadComponent: () => import('./solicitudes-personal').then(m => m.SolicitudesPersonal) },
  ...demostracion,
  { path: '**', children: [] },
];
