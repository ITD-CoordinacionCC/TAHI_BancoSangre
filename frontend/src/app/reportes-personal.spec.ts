import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ReportesPersonal } from './reportes-personal';

describe('Reportes del personal', () => {
  beforeEach(() => TestBed.configureTestingModule({ imports: [ReportesPersonal], providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  function iniciar() {
    const fixture = TestBed.createComponent(ReportesPersonal), http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['reportes'], tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    function llenar(nombre: string, valor: string) {
      const campo = vista.querySelector<HTMLInputElement>(`[formControlName="${nombre}"]`)!;
      campo.value = valor; campo.dispatchEvent(new Event('input'));
    }
    function enviar() { vista.querySelector('form')!.dispatchEvent(new Event('submit')); fixture.detectChanges(); }
    return { fixture, http, vista, llenar, enviar };
  }
  it('muestra por separado demanda y consumo del periodo', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar('desde', '2026-12-01T00:00'); llenar('hasta', '2026-12-02T00:00'); enviar();
    const demanda = http.expectOne(r => r.url === '/api/personal/reportes/demanda');
    const consumo = http.expectOne(r => r.url === '/api/personal/reportes/consumo');
    http.expectOne(r => r.url === '/api/personal/reportes/donadores').flush({ donadoresUnicos: 3, evaluaciones: 4, donaciones: 2 });
    expect(demanda.request.params.get('desde')).toBe(new Date('2026-12-01T00:00').toISOString());
    demanda.flush([{ componente: 'ERITROCITOS', solicitadas: 4, entregadas: 2, pendientes: 2 }]);
    consumo.flush([{ modulo: 'URGENCIAS', entregadas: 2, devueltasRecibidas: 1, transfundidas: 1 }]);
    fixture.detectChanges();
    expect(vista.textContent).toContain('Eritrocitos'); expect(vista.textContent).toContain('URGENCIAS');
    expect(vista.textContent).toContain('Devoluciones recibidas');
    expect(vista.textContent).toContain('Donadores únicos');
  });
  it('valida que el fin sea posterior al inicio', () => {
    const { http, vista, llenar, enviar } = iniciar();
    llenar('desde', '2026-12-02T00:00'); llenar('hasta', '2026-12-01T00:00'); enviar();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('posterior');
    http.expectNone(r => r.url.startsWith('/api/personal/reportes/'));
  });
  it('no presenta datos vacíos cuando falla una consulta', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar('desde', '2026-12-01T00:00'); llenar('hasta', '2026-12-02T00:00'); enviar();
    const demanda = http.expectOne(r => r.url === '/api/personal/reportes/demanda');
    const consumo = http.expectOne(r => r.url === '/api/personal/reportes/consumo');
    http.expectOne(r => r.url === '/api/personal/reportes/donadores').flush({ donadoresUnicos: 0, evaluaciones: 0, donaciones: 0 });
    demanda.flush([]); consumo.flush(null, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('no tiene permiso');
    expect(vista.textContent).not.toContain('No hay datos de demanda');
  });
});
