import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from './app';

describe('Estado de la API', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: '**', children: [] }])],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('muestra la API operativa tras recibir la respuesta', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const request = TestBed.inject(HttpTestingController).expectOne('/api/estado');
    expect(request.request.method).toBe('GET');
    request.flush({ servicio: 'Banco de Sangre', estado: 'operativa' });
    TestBed.inject(HttpTestingController).expectOne('/api/personal/sesion')
      .flush(null, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="status"]').textContent).toContain('API operativa');
  });

  it('muestra que la consulta falló si la API está indisponible', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController)
      .expectOne('/api/estado')
      .flush(null, { status: 503, statusText: 'Service Unavailable' });
    TestBed.inject(HttpTestingController).expectOne('/api/personal/sesion')
      .flush(null, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="status"]').textContent)
      .toContain('No se pudo consultar la API');
  });

  it('ofrece iniciar sesión cuando el backend requiere autenticación', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/estado').flush({ estado: 'operativa' });
    http.expectOne('/api/personal/sesion').flush(null, { status: 401, statusText: 'Unauthorized' });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('a[href="/api/personal/inicio"]').textContent)
      .toContain('Iniciar sesión con Seguridad');
  });

  it('envía el cierre por un formulario con el token CSRF incluido', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/estado').flush({ estado: 'operativa' });
    http.expectOne('/api/personal/sesion').flush({
      nombre: 'Operadora', roles: ['BS_MEDICO'], capacidades: ['consulta-inventario'], tokenCsrf: 'prueba-csrf',
    });
    fixture.detectChanges();

    const formulario = fixture.nativeElement.querySelector('form[action="/api/personal/salida"]');
    expect(formulario.method).toBe('post');
    expect(formulario.querySelector('input[name="__RequestVerificationToken"]').value).toBe('prueba-csrf');
    expect(formulario.textContent).toContain('Operadora');
    expect(fixture.nativeElement.querySelector('a[href="/personal/inventario"]')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('a[href="/inventario"]')).toBeNull();
  });
});
