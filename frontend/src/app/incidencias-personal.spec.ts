import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { IncidenciasPersonal } from './incidencias-personal';

describe('Incidencias de conservación', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  beforeEach(() => TestBed.configureTestingModule({ imports: [IncidenciasPersonal], providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  function iniciar(capacidades: string[]) {
    const fixture = TestBed.createComponent(IncidenciasPersonal), http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades, tokenCsrf: 'prueba' }); fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    function llenar(form: number, nombre: string, valor: string) {
      const campo = vista.querySelectorAll('form')[form].querySelector<HTMLInputElement | HTMLTextAreaElement>(`[formControlName="${nombre}"]`)!;
      campo.value = valor; campo.dispatchEvent(new Event('input')); fixture.detectChanges();
    }
    function enviar(form: number) { vista.querySelectorAll('form')[form].dispatchEvent(new Event('submit')); fixture.detectChanges(); }
    return { fixture, http, vista, llenar, enviar };
  }
  it('registra la incidencia con CSRF y conserva el UID al reintentar', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar(['operar-inventario']);
    llenar(0, 'equipo', uid); llenar(0, 'descripcion', 'Incidencia ficticia'); llenar(0, 'unidades', uid); enviar(0);
    const url = '/api/personal/inventario/incidencias-conservacion';
    const primera = http.expectOne(url); expect(primera.request.headers.get('X-BS-CSRF')).toBe('prueba');
    primera.flush(null, { status: 503, statusText: 'Error' }); fixture.detectChanges(); enviar(0);
    const segunda = http.expectOne(url); expect(segunda.request.body).toEqual(primera.request.body);
    segunda.flush(null, { status: 204, statusText: 'No Content' }); fixture.detectChanges();
    expect(vista.textContent).toContain('Incidencia registrada');
  });
  it('protege el formulario de resolución por capacidad', () => {
    const { vista } = iniciar(['operar-inventario']);
    expect(vista.textContent).not.toContain('Resolución de una unidad');
  });
  it('registra una resolución y muestra conflictos sin afirmar éxito', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar(['revision-clinica']);
    llenar(0, 'incidencia', uid); llenar(0, 'unidad', uid); llenar(0, 'evidencia', 'evaluación ficticia'); enviar(0);
    const url = `/api/personal/inventario/incidencias-conservacion/${uid}/unidades/${uid}/resolucion`;
    const req = http.expectOne(url); expect(req.request.body.disposicion).toBe('MANTENER_BLOQUEO');
    req.flush(null, { status: 409, statusText: 'Conflict' }); fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('conflicto');
    expect(vista.textContent).not.toContain('Resolución registrada');
  });
  it('rechaza un respaldo fallido con equipo recuperado', () => {
    const { http, vista, llenar, enviar, fixture } = iniciar(['operar-inventario']);
    llenar(1, 'incidencia', uid); llenar(1, 'evidencia', 'prueba');
    const resultado = vista.querySelectorAll('form')[1].querySelector<HTMLSelectElement>('[formControlName="resultado"]')!;
    resultado.value = 'FAILED'; resultado.dispatchEvent(new Event('change'));
    const recuperado = vista.querySelectorAll('form')[1].querySelector<HTMLSelectElement>('[formControlName="recuperado"]')!;
    recuperado.value = 'si'; recuperado.dispatchEvent(new Event('change')); fixture.detectChanges(); enviar(1);
    http.expectNone(r => r.url.includes('/confirmacion-respaldo'));
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('fallido');
  });
});
