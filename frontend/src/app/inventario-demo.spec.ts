import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { CREAR_SOCKET, InventarioDemo } from './inventario-demo';

class SocketFalso {
  onopen?: () => void;
  onmessage?: (evento: { data: string }) => void;
  onerror?: () => void;
  onclose?: () => void;
  close = vi.fn();
}

describe('Avisos de inventario de prueba', () => {
  let sockets: SocketFalso[];

  beforeEach(() => {
    vi.useFakeTimers();
    sockets = [];
    TestBed.configureTestingModule({
      imports: [InventarioDemo],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: CREAR_SOCKET, useValue: () => {
          const socket = new SocketFalso();
          sockets.push(socket);
          return socket as unknown as WebSocket;
        } },
      ],
    });
  });

  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    vi.useRealTimers();
  });

  it('consulta de nuevo tras un aviso y al reconectar; ignora mensajes inválidos', () => {
    const fixture = TestBed.createComponent(InventarioDemo);
    const http = TestBed.inject(HttpTestingController);
    const inventario = { conteo: { disponibles: 1, reservadas: 0, bloqueadas: 0 } };
    http.expectOne('/api/demo/inventario').flush(inventario);

    sockets[0].onopen?.();
    http.expectOne('/api/demo/inventario').flush(inventario);
    sockets[0].onmessage?.({ data: '{no es json' });
    sockets[0].onmessage?.({ data: '{"tipo":"otro"}' });
    http.expectNone('/api/demo/inventario');
    sockets[0].onmessage?.({ data: '{"tipo":"inventario.actualizado"}' });
    http.expectOne('/api/demo/inventario').flush({ conteo: { disponibles: 2, reservadas: 0, bloqueadas: 0 } });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Disponibles: 2');

    sockets[0].onclose?.();
    vi.advanceTimersByTime(1000);
    expect(sockets).toHaveLength(2);
    sockets[1].onopen?.();
    http.expectOne('/api/demo/inventario').flush(inventario);
    fixture.destroy();
    expect(sockets[1].close).toHaveBeenCalled();
    sockets[1].onclose?.();
    vi.advanceTimersByTime(30000);
    expect(sockets).toHaveLength(2);
  });

  it('muestra error en vez de interpretar una consulta fallida como cero', () => {
    const fixture = TestBed.createComponent(InventarioDemo);
    TestBed.inject(HttpTestingController).expectOne('/api/demo/inventario')
      .flush(null, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No se pudo consultar el inventario');
    fixture.destroy();
  });
});
