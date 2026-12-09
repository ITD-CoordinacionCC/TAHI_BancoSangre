import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from './app';

describe('Estado de la API', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('muestra la API operativa tras recibir la respuesta', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const request = TestBed.inject(HttpTestingController).expectOne('/api/estado');
    expect(request.request.method).toBe('GET');
    request.flush({ servicio: 'Banco de Sangre', estado: 'operativa' });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="status"]').textContent).toContain('API operativa');
  });

  it('muestra que la consulta falló si la API está indisponible', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController)
      .expectOne('/api/estado')
      .flush(null, { status: 503, statusText: 'Service Unavailable' });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="status"]').textContent)
      .toContain('No se pudo consultar la API');
  });
});
