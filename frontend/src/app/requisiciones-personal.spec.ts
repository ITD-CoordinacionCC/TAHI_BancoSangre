import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { RequisicionesPersonal } from './requisiciones-personal';

describe('Requisiciones a Almacén', () => {
  const area = '12345678-1234-4234-8234-123456789012';
  beforeEach(() => TestBed.configureTestingModule({ imports: [RequisicionesPersonal], providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  function iniciar(capacidades: string[]) {
    const fixture = TestBed.createComponent(RequisicionesPersonal);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades, tokenCsrf: 'csrf-prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    function rellenar(selector: string, valor: string) {
      const input = vista.querySelector<HTMLInputElement>(selector)!;
      input.value = valor; input.dispatchEvent(new Event('input')); fixture.detectChanges();
    }
    function enviar(indice: number) { vista.querySelectorAll('form')[indice].dispatchEvent(new Event('submit')); fixture.detectChanges(); }
    return { fixture, http, vista, rellenar, enviar };
  }
  it('guarda un borrador con CSRF y muestra el UID sin enviarlo a Almacén', () => {
    const { fixture, http, vista, rellenar, enviar } = iniciar(['preparar-requisicion']);
    rellenar('[formControlName="area"]', area);
    rellenar('[formControlName="borradorUid"]', area);
    rellenar('[formControlName="clave"]', 'BOL-RECOL-450');
    rellenar('[formControlName="cantidad"]', '2');
    rellenar('[formControlName="unidadBase"]', 'PZA');
    enviar(0);
    const req = http.expectOne(r => r.method === 'PUT' && r.url.startsWith('/api/personal/almacen/borradores/'));
    expect(req.request.headers.get('X-BS-CSRF')).toBe('csrf-prueba');
    expect(req.request.body).toEqual({ areaSolicitanteId: area, prioridad: 'NORMAL', partidas: [{ clave: 'BOL-RECOL-450', cantidad: 2, unidadBase: 'PZA' }] });
    req.flush({ borradorId: area }); fixture.detectChanges();
    expect(vista.textContent).toContain('Borrador guardado');
    expect(vista.querySelectorAll('form')).toHaveLength(1);
    http.expectNone(r => r.method === 'POST');
  });
  it('reutiliza el mismo UID al reintentar la confirmación pendiente', () => {
    const { fixture, http, vista, rellenar, enviar } = iniciar(['confirmar-requisicion']);
    rellenar('[formControlName="uid"]', area); enviar(0);
    const url = `/api/personal/almacen/borradores/${area}/confirmacion`;
    const primero = http.expectOne(url);
    expect(primero.request.headers.get('X-BS-CSRF')).toBe('csrf-prueba');
    primero.flush({ borradorId: area, estado: 0, almacenId: null, folio: null }, { status: 202, statusText: 'Accepted' });
    fixture.detectChanges(); expect(vista.textContent).toContain('confirmación sigue pendiente');
    enviar(0);
    http.expectOne(url).flush({ borradorId: area, estado: 1, almacenId: area, folio: 'ALM-1' });
    fixture.detectChanges(); expect(vista.textContent).toContain('ALM-1');
  });
  it('informa un conflicto sin crear una requisición nueva', () => {
    const { fixture, http, vista, rellenar, enviar } = iniciar(['confirmar-requisicion']);
    rellenar('[formControlName="uid"]', area); enviar(0);
    http.expectOne(`/api/personal/almacen/borradores/${area}/confirmacion`).flush({}, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('requiere revisión');
  });
  it('no atribuye al borrador un acuse que pertenece a otro', () => {
    const { fixture, http, vista, rellenar, enviar } = iniciar(['confirmar-requisicion']);
    rellenar('[formControlName="uid"]', area); enviar(0);
    http.expectOne(`/api/personal/almacen/borradores/${area}/confirmacion`).flush({
      borradorId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', estado: 1, almacenId: area, folio: 'ALM-1',
    });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('no identifica el borrador');
    expect(vista.textContent).not.toContain('Almacén registró la requisición');
  });
  it('valida el borrador antes de guardarlo', () => {
    const { http, vista, enviar } = iniciar(['preparar-requisicion']);
    enviar(0);
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('Revisa');
    http.expectNone(r => r.method === 'PUT');
  });
  it('permite reintentar un borrador conocido con los mismos datos tras un fallo', () => {
    const { fixture, http, vista, rellenar, enviar } = iniciar(['preparar-requisicion']);
    rellenar('[formControlName="borradorUid"]', area);
    rellenar('[formControlName="area"]', area);
    rellenar('[formControlName="clave"]', 'BOL-RECOL-450');
    rellenar('[formControlName="unidadBase"]', 'PZA');
    enviar(0);
    const url = `/api/personal/almacen/borradores/${area}`;
    const primero = http.expectOne(url);
    const datos = primero.request.body;
    primero.flush({}, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('Conserva el UID');
    enviar(0);
    const segundo = http.expectOne(url);
    expect(segundo.request.body).toEqual(datos);
    segundo.flush({ borradorId: area });
  });
  it('no afirma que se guardó si la respuesta identifica otro borrador', () => {
    const { fixture, http, vista, rellenar, enviar } = iniciar(['preparar-requisicion']);
    rellenar('[formControlName="borradorUid"]', area);
    rellenar('[formControlName="area"]', area);
    rellenar('[formControlName="clave"]', 'BOL-RECOL-450');
    rellenar('[formControlName="unidadBase"]', 'PZA');
    enviar(0);
    http.expectOne(`/api/personal/almacen/borradores/${area}`).flush({ borradorId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('no identifica el borrador');
    expect(vista.textContent).not.toContain('Borrador guardado');
  });
});
