import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SuministroPersonal } from './suministro-personal';

describe('Suministro del personal', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  const folio = 'SOL-123456';
  beforeEach(() => TestBed.configureTestingModule({ imports: [SuministroPersonal], providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  function iniciar(capacidades = ['despacho']) {
    const fixture = TestBed.createComponent(SuministroPersonal), http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades, tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    function llenar(indice: number, nombre: string, valor: string) {
      const campo = vista.querySelectorAll('form')[indice].querySelector<HTMLInputElement | HTMLTextAreaElement>(`[formControlName="${nombre}"]`)!;
      campo.value = valor; campo.dispatchEvent(new Event(campo.tagName === 'SELECT' ? 'change' : 'input')); fixture.detectChanges();
    }
    function enviar(indice: number) { vista.querySelectorAll('form')[indice].dispatchEvent(new Event('submit')); fixture.detectChanges(); }
    return { fixture, http, vista, llenar, enviar };
  }
  it('registra el cruce incompatible con CSRF y no ofrece el despacho al rol clínico', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar(['registrar-cruce']);
    expect(vista.querySelectorAll('form')).toHaveLength(1);
    llenar(0, 'folio', folio); llenar(0, 'unidad', uid); llenar(0, 'muestra', uid);
    llenar(0, 'resultado', 'incompatible'); enviar(0);
    const req = http.expectOne(`/api/personal/solicitudes/${folio}/unidades/${uid}/cruce`);
    expect(req.request.headers.get('X-BS-CSRF')).toBe('prueba');
    expect(req.request.body).toEqual({ uidMuestra: uid, compatible: false });
    req.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    expect(vista.textContent).toContain('Revisa otra unidad');
  });
  it('exige elegir el resultado antes de enviar el cruce', () => {
    const { http, vista, llenar, enviar } = iniciar(['registrar-cruce']);
    llenar(0, 'folio', folio); llenar(0, 'unidad', uid); llenar(0, 'muestra', uid); enviar(0);
    http.expectNone(r => r.url.endsWith('/cruce'));
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('resultado del cruce');
  });
  it('reserva una unidad con el permiso y token CSRF', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar(0, 'folio', folio); llenar(0, 'unidad', uid); enviar(0);
    const req = http.expectOne(`/api/personal/solicitudes/${folio}/reservas/${uid}`);
    expect(req.request.method).toBe('POST'); expect(req.request.headers.get('X-BS-CSRF')).toBe('prueba');
    req.flush({ folio }); fixture.detectChanges(); expect(vista.textContent).toContain('Reserva registrada');
  });
  it('conserva el UID de la entrega y los datos cuando se reintenta', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar(1, 'folio', folio); llenar(1, 'operacion', uid); llenar(1, 'unidades', uid); enviar(1);
    const url = `/api/personal/solicitudes/${folio}/entregas`;
    const primero = http.expectOne(url);
    expect(primero.request.headers.get('X-BS-CSRF')).toBe('prueba');
    primero.flush(null, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges(); expect(vista.querySelector('[role="alert"]')?.textContent).toContain('Conserva el UID');
    enviar(1);
    const segundo = http.expectOne(url);
    expect(segundo.request.body).toEqual(primero.request.body);
    segundo.flush({ folioEntrega: 'ENT-1', folioSolicitud: folio, unidades: [uid] }); fixture.detectChanges();
    expect(vista.textContent).toContain('ENT-1');
  });
  it('rechaza unidades repetidas antes de enviar', () => {
    const { http, vista, llenar, enviar } = iniciar();
    llenar(1, 'folio', folio); llenar(1, 'operacion', uid); llenar(1, 'unidades', `${uid}\n${uid}`); enviar(1);
    http.expectNone(r => r.url.endsWith('/entregas'));
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('distintos');
  });
  it('informa conflictos sin presentar un acuse', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar(1, 'folio', folio); llenar(1, 'operacion', uid); llenar(1, 'unidades', uid); enviar(1);
    http.expectOne(`/api/personal/solicitudes/${folio}/entregas`).flush(null, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('conflicto');
    expect(vista.textContent).not.toContain('Entrega registrada');
  });
  it('no da por confirmada una entrega con datos diferentes a los enviados', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar(1, 'folio', folio); llenar(1, 'operacion', uid); llenar(1, 'unidades', uid); enviar(1);
    http.expectOne(`/api/personal/solicitudes/${folio}/entregas`).flush({
      folioEntrega: 'ENT-1', folioSolicitud: folio, unidades: ['aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'],
    });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('no confirma los datos');
    expect(vista.textContent).not.toContain('Entrega registrada');
  });
});
