import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { RefrigeracionPersonal } from './refrigeracion-personal';

describe('Consulta de refrigeración', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  const url = `/api/personal/refrigeracion/equipos/${uid}`;
  beforeEach(() => TestBed.configureTestingModule({ imports: [RefrigeracionPersonal], providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  function iniciar(capacidades = ['consulta-inventario']) {
    const fixture = TestBed.createComponent(RefrigeracionPersonal);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades, tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    function consultar(valor: string) {
      const campo = vista.querySelector<HTMLInputElement>('#equipo-refrigeracion')!;
      campo.value = valor; campo.dispatchEvent(new Event('input'));
      vista.querySelector('form')!.dispatchEvent(new Event('submit'));
      fixture.detectChanges();
    }
    return { fixture, http, vista, consultar };
  }
  it('presenta el estado y la temperatura del equipo', () => {
    const { fixture, http, vista, consultar } = iniciar();
    consultar(uid);
    http.expectOne(url).flush({ equipoUid: uid, nombre: 'Equipo 1', estado: 'OPERATIVO', respaldo: 'ACTIVO', mantenimientos: [] });
    http.expectOne(`${url}/temperatura`).flush({ equipoUid: uid, estado: 'FUERA_DE_RANGO', enRango: false,
      lectura: { celsius: 8, medidaUtc: '2026-12-11T12:00:00Z', origen: 'MANUAL' } });
    fixture.detectChanges();
    expect(vista.textContent).toContain('Equipo 1');
    expect(vista.textContent).toContain('Fuera de rango');
    expect(vista.textContent).toContain('8 °C');
  });
  it('evita consultas con un UID inválido', () => {
    const { http, vista, consultar } = iniciar();
    consultar('inválido');
    http.expectNone(req => req.url.includes('/refrigeracion/equipos/'));
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('UID de equipo válido');
  });
  it('no muestra datos si falla una de las consultas', () => {
    const { fixture, http, vista, consultar } = iniciar();
    consultar(uid);
    const equipo = http.expectOne(url);
    const temperatura = http.expectOne(`${url}/temperatura`);
    equipo.flush({ equipoUid: uid, nombre: 'Equipo 1', estado: 'OPERATIVO', respaldo: 'ACTIVO', mantenimientos: [] });
    temperatura.flush(null, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('No se pudo consultar');
    expect(vista.textContent).not.toContain('Equipo 1');
  });
  it('registra la lectura con CSRF y conserva el UID al reintentar', () => {
    const { fixture, http, vista, consultar } = iniciar(['consulta-inventario', 'operar-inventario']);
    consultar(uid);
    http.expectOne(url).flush({ equipoUid: uid, nombre: 'Equipo 1', estado: 'OPERATIVO', respaldo: 'ACTIVO', mantenimientos: [] });
    http.expectOne(`${url}/temperatura`).flush({ equipoUid: uid, estado: 'SIN_LECTURA', enRango: null, lectura: null });
    fixture.detectChanges();
    const campos: [string, string][] = [['medida', '2020-01-02T12:00'], ['celsius', '4.5'], ['origen', 'MANUAL']];
    for (const [nombre, valor] of campos) {
      const campo = vista.querySelector<HTMLInputElement>(`[formControlName="${nombre}"]`)!;
      campo.value = valor; campo.dispatchEvent(new Event('input'));
    }
    vista.querySelectorAll('form')[1].dispatchEvent(new Event('submit')); fixture.detectChanges();
    const primera = http.expectOne(`${url}/lecturas`);
    expect(primera.request.headers.get('X-BS-CSRF')).toBe('prueba');
    expect(primera.request.body.celsius).toBe(4.5);
    primera.flush(null, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    vista.querySelectorAll('form')[1].dispatchEvent(new Event('submit')); fixture.detectChanges();
    const segunda = http.expectOne(`${url}/lecturas`);
    expect(segunda.request.body.eventoUid).toBe(primera.request.body.eventoUid);
    segunda.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne(url).flush({ equipoUid: uid, nombre: 'Equipo 1', estado: 'OPERATIVO', respaldo: 'ACTIVO', mantenimientos: [] });
    http.expectOne(`${url}/temperatura`).flush({ equipoUid: uid, estado: 'EN_RANGO', enRango: true,
      lectura: { celsius: 4.5, medidaUtc: '2020-01-02T18:00:00Z', origen: 'MANUAL' } });
    fixture.detectChanges();
    expect(vista.textContent).toContain('Lectura registrada');
  });
});
