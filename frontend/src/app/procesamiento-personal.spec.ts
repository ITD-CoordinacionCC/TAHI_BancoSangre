import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ProcesamientoPersonal } from './procesamiento-personal';

describe('Procesamiento de unidades', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  beforeEach(() => TestBed.configureTestingModule({ imports: [ProcesamientoPersonal],
    providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('conserva el UID de revisión al reintentar y precarga la liberación solo tras confirmarla', () => {
    const fixture = TestBed.createComponent(ProcesamientoPersonal);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({
      roles: [], capacidades: ['registrar-revision-liberacion', 'revision-clinica'], tokenCsrf: 'prueba',
    });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    const formulario = vista.querySelector('form')!;
    for (const [campo, valor] of [['unidad', uid], ['resultadoAboUid', uid],
      ['resultadoRhUid', 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'], ['validaHasta', '2099-01-01T10:00'], ['referencia', 'REF-PRUEBA']]) {
      const entrada = formulario.querySelector<HTMLInputElement>(`[formControlName="${campo}"]`)!;
      entrada.value = valor;
      entrada.dispatchEvent(new Event('input'));
    }
    const prefijo = `/api/personal/inventario/unidades/${uid}/revisiones-liberacion/`;
    formulario.dispatchEvent(new Event('submit'));
    const primera = http.expectOne(peticion => peticion.url.startsWith(prefijo));
    expect(primera.request.method).toBe('PUT');
    expect(primera.request.headers.get('X-BS-CSRF')).toBe('prueba');
    primera.flush(null, { status: 503, statusText: 'Unavailable' });
    formulario.dispatchEvent(new Event('submit'));
    const segunda = http.expectOne(primera.request.url);
    expect(segunda.request.body).toEqual(primera.request.body);
    const revision = segunda.request.url.slice(prefijo.length);
    segunda.flush({ uid: revision });
    fixture.detectChanges();
    expect(vista.querySelector<HTMLInputElement>('[formControlName="revision"]')?.value).toBe(revision);
    http.expectNone(peticion => peticion.url.endsWith('/liberacion'));
  });

  it('exige revisión vigente y mantiene visible el rechazo del backend', () => {
    const fixture = TestBed.createComponent(ProcesamientoPersonal);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['revision-clinica'], tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    expect(vista.querySelectorAll('form')).toHaveLength(1);
    const formulario = vista.querySelector('form')!;
    function llenar(campo: string) {
      const entrada = formulario.querySelector<HTMLInputElement>(`[formControlName="${campo}"]`)!;
      entrada.value = uid;
      entrada.dispatchEvent(new Event('input'));
    }
    const ruta = `/api/personal/inventario/unidades/${uid}/liberacion`;
    llenar('uid'); formulario.dispatchEvent(new Event('submit'));
    http.expectNone(ruta);
    llenar('revision'); formulario.dispatchEvent(new Event('submit'));
    const peticion = http.expectOne(ruta);
    expect(peticion.request.headers.get('X-BS-CSRF')).toBe('prueba');
    expect(peticion.request.body).toEqual({ revisionUid: uid });
    peticion.flush(null, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('conflicto');
    expect(vista.textContent).not.toContain('Liberación registrada');
  });
});
