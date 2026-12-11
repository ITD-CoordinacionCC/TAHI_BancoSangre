import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { InventarioDemo } from './inventario-demo';

describe('Unidades listas para urgencias', () => {
  it('consulta solo existencias vigentes del componente sin crear una reserva', () => {
    TestBed.configureTestingModule({ imports: [InventarioDemo], providers: [provideHttpClient(), provideHttpClientTesting(),
      provideRouter([]), { provide: ActivatedRoute, useValue: { snapshot: { data: { personal: true, unidadesListas: true },
        queryParamMap: convertToParamMap({ folio: 'SOL-AGREGADA', componente: 'ERITROCITOS' }) } } },
    ] });
    const fixture = TestBed.createComponent(InventarioDemo);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['consulta-inventario'], tokenCsrf: 'prueba' });
    const inventario = http.expectOne(req => req.url === '/api/personal/inventario');
    expect(inventario.request.method).toBe('GET');
    expect(inventario.request.params.get('componente')).toBe('ERITROCITOS');
    expect(inventario.request.params.get('estado')).toBe('disponible');
    inventario.flush({ conteo: { disponibles: 0, reservadas: 0, bloqueadas: 0 }, unidades: [] });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('SOL-AGREGADA');
    expect(fixture.nativeElement.textContent).toContain('No hay unidades');
    http.verify();
  });
});
