import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, OnInit, inject, isDevMode, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterOutlet } from '@angular/router';
import { InventarioDemo } from './inventario-demo';

interface EstadoApi {
  servicio: string;
  estado: string;
}

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, InventarioDemo],
  templateUrl: './estado-api.html',
  styleUrl: './app.css'
})
export class App implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly estado = signal<'consultando' | 'operativa' | 'indisponible'>('consultando');
  protected readonly modoDesarrollo = isDevMode();
  protected readonly mostrarInventario = signal(false);

  ngOnInit(): void {
    this.http
      .get<EstadoApi>('/api/estado')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (respuesta) =>
          this.estado.set(respuesta?.estado === 'operativa' ? 'operativa' : 'indisponible'),
        error: () => this.estado.set('indisponible'),
      });
  }
}
