import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, InjectionToken, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, map, of, startWith, switchMap } from 'rxjs';

interface ConteoInventario {
  disponibles: number;
  reservadas: number;
  bloqueadas: number;
}

interface Inventario {
  conteo: ConteoInventario;
}

export const CREAR_SOCKET = new InjectionToken<(url: string) => WebSocket>('crear socket', {
  providedIn: 'root',
  factory: () => (url) => new WebSocket(url),
});

@Component({
  selector: 'app-inventario-demo',
  template: `
    <p role="status">{{ conexion() === 'conectado' ? 'Avisos conectados.' : 'Avisos desconectados; intentando reconectar.' }}</p>
    @if (estado() === 'consultando') { <p>Consultando inventario…</p> }
    @if (estado() === 'error') { <p>No se pudo consultar el inventario.</p> }
    @if (estado() === 'listo') {
      <p>Disponibles: {{ conteo()?.disponibles }} · Reservadas: {{ conteo()?.reservadas }} · Bloqueadas: {{ conteo()?.bloqueadas }}</p>
    }
  `,
})
export class InventarioDemo {
  private readonly http = inject(HttpClient);
  private readonly crearSocket = inject(CREAR_SOCKET);
  private readonly destroyRef = inject(DestroyRef);
  private readonly actualizar = new Subject<void>();
  private socket?: WebSocket;
  private temporizador?: ReturnType<typeof setTimeout>;
  private destruido = false;
  private intentos = 0;

  protected readonly conexion = signal<'conectado' | 'desconectado'>('desconectado');
  protected readonly estado = signal<'consultando' | 'listo' | 'error'>('consultando');
  protected readonly conteo = signal<ConteoInventario | null>(null);

  constructor() {
    this.actualizar.pipe(
      startWith(undefined),
      switchMap(() => this.http.get<Inventario>('/api/demo/inventario').pipe(
        map((inventario) => ({ inventario, error: false })),
        catchError(() => of({ inventario: null, error: true })),
      )),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe(({ inventario, error }) => {
      this.conteo.set(inventario?.conteo ?? null);
      this.estado.set(error ? 'error' : 'listo');
    });

    this.conectar();
    this.destroyRef.onDestroy(() => {
      this.destruido = true;
      clearTimeout(this.temporizador);
      this.socket?.close();
      this.actualizar.complete();
    });
  }

  private conectar(): void {
    if (this.destruido) return;
    const protocolo = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
    try {
      const socket = this.crearSocket(`${protocolo}//${window.location.host}/ws/inventario`);
      this.socket = socket;
      socket.onopen = () => {
        this.intentos = 0;
        this.conexion.set('conectado');
        this.actualizar.next();
      };
      socket.onmessage = (evento) => {
        try {
          if (typeof evento.data === 'string' && JSON.parse(evento.data)?.tipo === 'inventario.actualizado') {
            this.actualizar.next();
          }
        } catch { /* Ignorar mensajes que no son avisos válidos. */ }
      };
      socket.onerror = () => socket.close();
      socket.onclose = () => this.reconectar();
    } catch {
      this.reconectar();
    }
  }

  private reconectar(): void {
    if (this.destruido) return;
    this.conexion.set('desconectado');
    const demora = Math.min(1000 * 2 ** this.intentos++, 30000);
    this.temporizador = setTimeout(() => this.conectar(), demora);
  }
}
