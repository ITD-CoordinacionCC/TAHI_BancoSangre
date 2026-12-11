import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute } from '@angular/router';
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

  it('consulta con sesión de personal sin conectar si los avisos están deshabilitados', () => {
    TestBed.overrideProvider(ActivatedRoute, { useValue: { snapshot: { data: { personal: true } } } });
    const fixture = TestBed.createComponent(InventarioDemo);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['consulta-inventario'], tokenCsrf: 'prueba', avisosInventario: false });
    http.expectOne('/api/personal/inventario').flush({
      conteo: { disponibles: 0, reservadas: 0, bloqueadas: 0 }, unidades: [],
    });
    fixture.detectChanges();
    expect(sockets).toHaveLength(0);
    expect(fixture.nativeElement.textContent).toContain('No hay unidades para los filtros aplicados');
    fixture.destroy();
  });

  it('recarga el inventario autenticado tras recibir un aviso habilitado', () => {
    TestBed.overrideProvider(ActivatedRoute, { useValue: { snapshot: { data: { personal: true } } } });
    const fixture = TestBed.createComponent(InventarioDemo);
    const http = TestBed.inject(HttpTestingController);
    const inventario = { conteo: { disponibles: 0, reservadas: 0, bloqueadas: 0 }, unidades: [] };
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['consulta-inventario'], tokenCsrf: 'prueba', avisosInventario: true });
    http.expectOne('/api/personal/inventario').flush(inventario);
    fixture.detectChanges();
    TestBed.tick();
    expect(sockets).toHaveLength(1);
    sockets[0].onmessage?.({ data: '{"tipo":"inventario.actualizado"}' });
    vi.advanceTimersByTime(350);
    http.expectOne('/api/personal/inventario').flush(inventario);
    fixture.destroy();
  });

  it('consulta de nuevo tras un aviso y al reconectar; ignora mensajes inválidos', () => {
    const fixture = TestBed.createComponent(InventarioDemo);
    const http = TestBed.inject(HttpTestingController);
    const inventario = { conteo: { disponibles: 1, reservadas: 0, bloqueadas: 0 }, unidades: [] };
    http.expectOne('/api/demo/inventario').flush(inventario);

    sockets[0].onopen?.();
    http.expectOne('/api/demo/inventario').flush(inventario);
    sockets[0].onmessage?.({ data: '{no es json' });
    sockets[0].onmessage?.({ data: '{"tipo":"otro"}' });
    http.expectNone('/api/demo/inventario');
    sockets[0].onmessage?.({ data: '{"tipo":"inventario.actualizado"}' });
    vi.advanceTimersByTime(350);
    http.expectOne('/api/demo/inventario').flush({
      ...inventario, conteo: { ...inventario.conteo, disponibles: 2 },
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.metricas dd').textContent).toBe('2');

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

  it('conserva los filtros aplicados al recibir avisos', () => {
    const fixture = TestBed.createComponent(InventarioDemo);
    const http = TestBed.inject(HttpTestingController);
    const conteo = { disponibles: 0, reservadas: 1, bloqueadas: 0 };
    http.expectOne('/api/demo/inventario').flush({ conteo, unidades: [] });
    fixture.detectChanges();
    const componente = fixture.nativeElement.querySelector('select');
    componente.value = 'ERITROCITOS';
    componente.dispatchEvent(new Event('change'));
    fixture.nativeElement.querySelector('form').dispatchEvent(new Event('submit'));
    const url = '/api/demo/inventario?componente=ERITROCITOS';
    const unidad = { uid: 'abc', componente: 'ERITROCITOS', estado: 'reservada', ubicacion: 'A1' };
    http.expectOne(url).flush({ conteo, unidades: [unidad] });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('tbody tr').textContent).toContain('A1');

    sockets[0].onmessage?.({ data: '{"tipo":"inventario.actualizado"}' });
    vi.advanceTimersByTime(350);
    http.expectOne(url).flush({ conteo, unidades: [] });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No hay unidades para los filtros aplicados');
    fixture.destroy();
  });
});
