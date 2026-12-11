import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { TrazabilidadUnidad } from './trazabilidad-unidad';

describe('Trazabilidad de una unidad', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  const url = `/api/personal/inventario/unidades/${uid}/trazabilidad`;
  beforeEach(() => TestBed.configureTestingModule({ imports: [TrazabilidadUnidad], providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  function iniciar() {
    const fixture = TestBed.createComponent(TrazabilidadUnidad);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['trazabilidad'], tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    const consultar = (valor: string) => {
      const campo = vista.querySelector<HTMLInputElement>('#unidad-trazabilidad')!;
      campo.value = valor;
      campo.dispatchEvent(new Event('input'));
      vista.querySelector('form')!.dispatchEvent(new Event('submit'));
      fixture.detectChanges();
    };
    return { fixture, http, vista, consultar };
  }

  it('presenta el historial y el destino de la unidad', () => {
    const { fixture, http, vista, consultar } = iniciar();
    consultar(uid);
    http.expectOne(url).flush({ unidadUid: uid, donacionUid: null, estado: 'ENTREGADA',
      movimientos: [{ tipo: 'TRASLADO', fechaUtc: '2026-12-11T12:00:00Z', responsableUid: uid, origenUid: null, destinoUid: uid, motivo: 'Prueba' }],
      destinos: [{ entregaUid: uid, folio: 'ENT-01', destino: null, fechaUtc: '2026-12-11T13:00:00Z' }] });
    fixture.detectChanges();
    expect(vista.textContent).toContain('TRASLADO');
    expect(vista.textContent).toContain('ENT-01');
    expect(vista.textContent).toContain('Sin reportar');
  });

  it('no envía un UID inválido', () => {
    const { http, vista, consultar } = iniciar();
    consultar('no-es-uid');
    http.expectNone(req => req.url.includes('/trazabilidad'));
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('UID de unidad válido');
  });

  it.each([[401, 'sesión venció'], [403, 'no tiene permiso'], [404, 'No se encontró'], [429, 'límite de peticiones']])
    ('informa el error %s', (codigo, mensaje) => {
      const { fixture, http, vista, consultar } = iniciar();
      consultar(uid);
      http.expectOne(url).flush(null, { status: codigo, statusText: 'Error' });
      fixture.detectChanges();
      expect(vista.querySelector('[role="alert"]')?.textContent).toContain(mensaje);
    });
});
