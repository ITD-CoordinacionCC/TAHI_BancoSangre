import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, OnInit, inject, isDevMode, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { take } from 'rxjs';
import { SesionPersonal, esCuenta } from './sesion-personal';

interface EstadoApi {
  servicio: string;
  estado: string;
}

@Component({
  selector: 'app-root',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './estado-api.html',
  styleUrl: './app.css'
})
export class App implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  private readonly sesionPersonal = inject(SesionPersonal);
  protected readonly estado = signal<'consultando' | 'operativa' | 'indisponible'>('consultando');
  protected readonly modoDesarrollo = isDevMode();
  protected readonly sesion = this.sesionPersonal.estado;
  protected readonly esCuenta = esCuenta;

  ngOnInit(): void {
    this.http
      .get<EstadoApi>('/api/estado')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (respuesta) =>
          this.estado.set(respuesta?.estado === 'operativa' ? 'operativa' : 'indisponible'),
        error: () => this.estado.set('indisponible'),
      });
    this.sesionPersonal.resuelta.pipe(take(1), takeUntilDestroyed(this.destroyRef))
      .subscribe(cuenta => {
        if (this.router.url !== '/') return;
        if (esCuenta(cuenta) && cuenta.capacidades.includes('trazabilidad')) {
          void this.router.navigateByUrl('/personal/solicitudes');
        } else if (esCuenta(cuenta) && cuenta.capacidades.includes('consulta-inventario')) {
          void this.router.navigateByUrl('/personal/inventario');
        } else if (esCuenta(cuenta) && cuenta.capacidades.includes('consultar-almacen')) {
          void this.router.navigateByUrl('/personal/almacen');
        } else if (esCuenta(cuenta) && (cuenta.capacidades.includes('preparar-requisicion') || cuenta.capacidades.includes('confirmar-requisicion'))) {
          void this.router.navigateByUrl('/personal/requisiciones');
        } else if (esCuenta(cuenta) && cuenta.capacidades.includes('reportes')) {
          void this.router.navigateByUrl('/personal/reportes');
        } else if (esCuenta(cuenta) && cuenta.capacidades.includes('registrar-laboratorio')) {
          void this.router.navigateByUrl('/personal/laboratorio');
        } else if (esCuenta(cuenta) && (cuenta.capacidades.includes('gestion-donadores') || cuenta.capacidades.includes('evaluar-donador'))) {
          void this.router.navigateByUrl('/personal/donadores');
        } else if (esCuenta(cuenta) && (cuenta.capacidades.includes('despacho') || cuenta.capacidades.includes('registrar-cruce'))) {
          void this.router.navigateByUrl('/personal/suministro');
        } else if (esCuenta(cuenta) && cuenta.capacidades.includes('operar-inventario')) {
          void this.router.navigateByUrl('/personal/operacion-inventario');
        } else if (esCuenta(cuenta) && cuenta.capacidades.includes('revision-clinica')) {
          void this.router.navigateByUrl('/personal/incidencias');
        } else if (esCuenta(cuenta) && (cuenta.capacidades.includes('solicitar-liberacion-urgente') || cuenta.capacidades.includes('autorizar-liberacion-urgente'))) {
          void this.router.navigateByUrl('/personal/urgencias');
        } else if (esCuenta(cuenta) && (cuenta.capacidades.includes('recibir-devoluciones') || cuenta.capacidades.includes('resolver-devoluciones') || cuenta.capacidades.includes('hemovigilancia'))) {
          void this.router.navigateByUrl('/personal/operaciones-clinicas');
        } else if (esCuenta(cuenta) && cuenta.capacidades.includes('registrar-revision-liberacion')) {
          void this.router.navigateByUrl('/personal/procesamiento');
        } else if (cuenta === null && this.modoDesarrollo) {
          void this.router.navigateByUrl('/inventario');
        }
      });
  }
}
