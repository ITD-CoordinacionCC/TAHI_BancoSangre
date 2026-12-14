import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AlertasCaducidad } from './alertas-caducidad';

describe('Alertas de caducidad', () => {
  beforeEach(() => TestBed.configureTestingModule({
    imports: [AlertasCaducidad], providers: [provideHttpClient(), provideHttpClientTesting()],
  }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  function iniciar() {
    const fixture = TestBed.createComponent(AlertasCaducidad);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['consulta-inventario'], tokenCsrf: 'prueba' });
    const inicial = http.expectOne('/api/personal/inventario/alertas-caducidad?horas=24');
    return { fixture, http, inicial, vista: fixture.nativeElement as HTMLElement };
  }

  it('muestra las unidades próximas a caducar con datos de la API', () => {
    const { fixture, inicial, vista } = iniciar();
    inicial.flush([{ unidadUid: 'unidad-prueba', componente: 'ERITROCITOS', estado: 'AVAILABLE', caducidadUtc: '2026-12-12T10:00:00Z' }]);
    fixture.detectChanges();
    expect(vista.textContent).toContain('unidad-prueba');
    expect(vista.textContent).toContain('Eritrocitos');
    expect(vista.textContent).toContain('12/12/2026 10:00');
  });

  it('muestra un resultado vacío y valida el horizonte', () => {
    const { fixture, inicial, http, vista } = iniciar();
    inicial.flush([]);
    fixture.detectChanges();
    expect(vista.textContent).toContain('No hay alertas en los estados incluidos');
    const campo = vista.querySelector<HTMLInputElement>('#horizonte-caducidad')!;
    campo.value = '721';
    campo.dispatchEvent(new Event('input'));
    vista.querySelector('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('entre 1 y 720');
    http.expectNone(req => req.url.includes('alertas-caducidad'));
  });

  it('distingue un fallo de consulta de una lista vacía', () => {
    const { fixture, inicial, vista } = iniciar();
    inicial.flush(null, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('No se pudieron consultar');
    expect(vista.textContent).not.toContain('No hay alertas en los estados incluidos');
  });
});
