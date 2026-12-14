import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { OperacionInventario } from './operacion-inventario';

describe('Operaciones de inventario', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  const otro = '12345678-1234-4234-8234-123456789013';
  beforeEach(() => TestBed.configureTestingModule({ imports: [OperacionInventario], providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  function iniciar() {
    const fixture = TestBed.createComponent(OperacionInventario), http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['operar-inventario'], tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    function llenar(form: number, nombre: string, valor: string) {
      const campo = vista.querySelectorAll('form')[form].querySelector<HTMLInputElement | HTMLTextAreaElement>(`[formControlName="${nombre}"]`)!;
      campo.value = valor; campo.dispatchEvent(new Event('input')); fixture.detectChanges();
    }
    function enviar(form: number) { vista.querySelectorAll('form')[form].dispatchEvent(new Event('submit')); fixture.detectChanges(); }
    return { fixture, http, vista, llenar, enviar };
  }
  it('registra un traslado con CSRF y conserva el UID en un reintento', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar(0, 'unidad', uid); llenar(0, 'origen', uid); llenar(0, 'destino', otro); llenar(0, 'motivo', 'traslado'); enviar(0);
    const url = `/api/personal/inventario/unidades/${uid}/traslados`;
    const primera = http.expectOne(url); expect(primera.request.headers.get('X-BS-CSRF')).toBe('prueba');
    primera.flush(null, { status: 503, statusText: 'Error' }); fixture.detectChanges(); enviar(0);
    const segunda = http.expectOne(url); expect(segunda.request.body).toEqual(primera.request.body);
    segunda.flush(null, { status: 204, statusText: 'No Content' }); fixture.detectChanges();
    expect(vista.textContent).toContain('Traslado registrado');
  });
  it('no permite un traslado con origen y destino iguales', () => {
    const { http, vista, llenar, enviar } = iniciar();
    llenar(0, 'unidad', uid); llenar(0, 'origen', uid); llenar(0, 'destino', uid); llenar(0, 'motivo', 'prueba'); enviar(0);
    http.expectNone(r => r.url.includes('/traslados'));
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('diferentes');
  });
  it('admite conteo físico en cero y muestra las diferencias', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar(2, 'ubicacion', uid); llenar(2, 'motivo', 'conteo físico'); enviar(2);
    const req = http.expectOne(`/api/personal/inventario/ubicaciones/${uid}/conciliaciones`);
    expect(req.request.body.unidadesObservadas).toEqual([]);
    req.flush({ operacionUid: otro, ubicacionUid: uid, faltantes: [otro], sobrantes: [] }); fixture.detectChanges();
    expect(vista.textContent).toContain('Faltantes: 1'); expect(vista.textContent).toContain(otro);
  });
  it('informa un conflicto al dar de baja sin mostrar éxito', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar(1, 'unidad', uid); llenar(1, 'motivo', 'prueba'); llenar(1, 'destino', 'descarte'); enviar(1);
    http.expectOne(`/api/personal/inventario/unidades/${uid}/baja`).flush(null, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges(); expect(vista.querySelector('[role="alert"]')?.textContent).toContain('conflicto');
    expect(vista.textContent).not.toContain('Baja registrada');
  });
});
