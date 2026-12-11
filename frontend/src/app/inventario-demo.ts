import { DatePipe } from '@angular/common';
import { Component, DestroyRef, InjectionToken, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { Subject, auditTime, catchError, map, of, startWith, switchMap } from 'rxjs';
import {
  BancoSangreApi, COMPONENTES, ESTADOS_UNIDAD, FiltroInventario, Inventario, describirError,
} from './banco-sangre-api';

export const CREAR_SOCKET = new InjectionToken<(url: string) => WebSocket>('crear socket', {
  providedIn: 'root',
  factory: () => (url) => new WebSocket(url),
});

@Component({
  selector: 'app-inventario-demo',
  imports: [DatePipe, ReactiveFormsModule],
  templateUrl: './inventario-demo.html',
})
export class InventarioDemo {
  private readonly api = inject(BancoSangreApi);
  private readonly crearSocket = inject(CREAR_SOCKET);
  private readonly destroyRef = inject(DestroyRef);
  private readonly actualizar = new Subject<void>();
  private readonly avisos = new Subject<void>();
  private filtroActivo: FiltroInventario = { componente: '', estado: '' };
  private socket?: WebSocket;
  private temporizador?: ReturnType<typeof setTimeout>;
  private destruido = false;
  private intentos = 0;
  protected readonly personal = inject(ActivatedRoute, { optional: true })?.snapshot.data['personal'] === true;

  protected readonly conexion = signal<'conectado' | 'desconectado'>('desconectado');
  protected readonly estado = signal<'consultando' | 'listo' | 'error'>('consultando');
  protected readonly inventario = signal<Inventario | null>(null);
  protected readonly error = signal('');
  protected readonly componentes = COMPONENTES;
  protected readonly estados = ESTADOS_UNIDAD;
  protected readonly filtro = new FormGroup({
    componente: new FormControl('', { nonNullable: true }),
    estado: new FormControl('', { nonNullable: true }),
  });

  constructor() {
    this.actualizar.pipe(
      startWith(undefined),
      switchMap(() => this.api.inventario(this.filtroActivo, this.personal).pipe(
        map((inventario) => ({ inventario, error: '' })),
        catchError((error: unknown) => of({ inventario: null, error: describirError(error, 'inventario') })),
      )),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe(({ inventario, error }) => {
      this.inventario.set(inventario);
      this.error.set(error);
      this.estado.set(error ? 'error' : 'listo');
    });

    if (!this.personal) {
      this.avisos.pipe(auditTime(350), takeUntilDestroyed(this.destroyRef))
        .subscribe(() => this.actualizar.next());
      this.conectar();
    }
    this.destroyRef.onDestroy(() => {
      this.destruido = true;
      clearTimeout(this.temporizador);
      this.socket?.close();
      this.actualizar.complete();
      this.avisos.complete();
    });
  }

  protected consultar(): void {
    this.filtroActivo = this.filtro.getRawValue();
    this.estado.set('consultando');
    this.inventario.set(null);
    this.actualizar.next();
  }

  protected nombreComponente(codigo: string): string {
    return COMPONENTES.find(componente => componente.codigo === codigo)?.nombre ?? codigo;
  }

  protected nombreEstado(codigo: string): string {
    return ESTADOS_UNIDAD.find(estado => estado.codigo === codigo)?.nombre ?? codigo;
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
            this.avisos.next();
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
