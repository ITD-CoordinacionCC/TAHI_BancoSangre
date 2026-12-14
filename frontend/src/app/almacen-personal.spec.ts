import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AlmacenPersonal } from './almacen-personal';

describe('Consulta de insumos de Almacén', () => {
  beforeEach(() => TestBed.configureTestingModule({
    imports: [AlmacenPersonal], providers: [provideHttpClient(), provideHttpClientTesting()],
  }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  function iniciar() {
    const fixture = TestBed.createComponent(AlmacenPersonal);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['consultar-almacen'], tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    function consultar(clave: string) {
      const campo = vista.querySelector<HTMLInputElement>('#clave-insumo')!;
      campo.value = clave;
      campo.dispatchEvent(new Event('input'));
      vista.querySelector('form')!.dispatchEvent(new Event('submit'));
      fixture.detectChanges();
    }
    return { fixture, http, vista, consultar };
  }

  it('muestra cero existencias como un resultado confirmado', () => {
    const { fixture, http, vista, consultar } = iniciar();
    consultar('BOL-RECOL-450');
    const peticion = http.expectOne('/api/personal/almacen/insumos/BOL-RECOL-450');
    expect(peticion.request.method).toBe('GET');
    peticion.flush({ estado: 0, disponibles: 0, unidadMedida: null });
    fixture.detectChanges();
    expect(vista.textContent).toContain('Existencia disponible');
    expect(vista.textContent).toContain('0');
    expect(vista.textContent).toContain('no informó la unidad');
  });

  it('distingue ausencia de coincidencias de cero', () => {
    const { fixture, http, vista, consultar } = iniciar();
    consultar('BOLSA');
    http.expectOne('/api/personal/almacen/insumos/BOLSA').flush({ estado: 'sinCoincidencias' });
    fixture.detectChanges();
    expect(vista.textContent).toContain('No se encontraron registros');
    expect(vista.textContent).not.toContain('Existencia disponible');
  });

  it('rechaza claves inválidas sin enviar una petición', () => {
    const { http, vista, consultar } = iniciar();
    consultar('clave con espacios');
    http.expectNone(req => req.url.startsWith('/api/personal/almacen/insumos/'));
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('Escribe una clave');
  });

  it.each([
    [403, 'no tiene permiso'], [429, 'límite de peticiones'], [503, 'No se pudo consultar'],
  ])('informa un error %s sin mostrar existencias', (codigo, mensaje) => {
    const { fixture, http, vista, consultar } = iniciar();
    consultar('BOLSA');
    http.expectOne('/api/personal/almacen/insumos/BOLSA').flush(null, { status: codigo, statusText: 'Error' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain(mensaje);
    expect(vista.textContent).not.toContain('Existencia disponible');
  });

  it('pide iniciar sesión de nuevo cuando vence', () => {
    const { fixture, http, vista, consultar } = iniciar();
    consultar('BOLSA');
    http.expectOne('/api/personal/almacen/insumos/BOLSA').flush(null, { status: 401, statusText: 'Unauthorized' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('sesión venció');
  });
});
