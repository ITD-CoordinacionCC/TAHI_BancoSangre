import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { OperacionesClinicasPersonal } from './operaciones-clinicas-personal';

describe('Devoluciones y hemovigilancia del personal', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  beforeEach(() => TestBed.configureTestingModule({ imports: [OperacionesClinicasPersonal],
    providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  function iniciar(capacidad: string) {
    const fixture = TestBed.createComponent(OperacionesClinicasPersonal);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: [capacidad], tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    function llenar(indice: number, campo: string, valor: string) {
      const entrada = vista.querySelectorAll('form')[indice].querySelector<HTMLInputElement>(`[formControlName="${campo}"]`)!;
      entrada.value = valor;
      entrada.dispatchEvent(new Event(entrada.tagName === 'SELECT' ? 'change' : 'input'));
    }
    function enviar(indice: number) {
      vista.querySelectorAll('form')[indice].dispatchEvent(new Event('submit'));
      fixture.detectChanges();
    }
    return { fixture, http, vista, llenar, enviar };
  }

  it('reintenta la recepción con el mismo UID de operación y confirma la revisión', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar('recibir-devoluciones');
    const ruta = `/api/personal/devoluciones/${uid}/recepcion`;
    llenar(0, 'uid', uid); llenar(0, 'condicion', 'Condición registrada'); enviar(0);
    const primera = http.expectOne(ruta);
    expect(primera.request.headers.get('X-BS-CSRF')).toBe('prueba');
    primera.flush(null, { status: 503, statusText: 'Unavailable' });
    enviar(0);
    const segunda = http.expectOne(ruta);
    expect(segunda.request.body).toEqual(primera.request.body);
    segunda.flush({ uid, estado: 'recibida_en_revision' });
    fixture.detectChanges();
    expect(vista.textContent).toContain('Devolución recibida en revisión');
    expect(vista.textContent).not.toContain('Cerrar reporte');
  });

  it('requiere evidencia antes de reincorporar una devolución', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar('resolver-devoluciones');
    const ruta = `/api/personal/devoluciones/${uid}`;
    llenar(0, 'uid', uid);
    vista.querySelector<HTMLButtonElement>('button[type="button"]')!.click();
    http.expectOne(ruta).flush({ uid, estado: 'recibida_en_revision' });
    fixture.detectChanges();
    llenar(1, 'decision', 'REINCORPORAR'); llenar(1, 'motivo', 'Decisión registrada'); enviar(1);
    http.expectNone(`${ruta}/resolucion`);
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('requiere evidencia');
    llenar(1, 'evidencia', 'Evidencia de prueba'); enviar(1);
    const peticion = http.expectOne(`${ruta}/resolucion`);
    expect(peticion.request.headers.get('X-BS-CSRF')).toBe('prueba');
    peticion.flush({ uid, estado: 'aceptada', codigoResolucion: 'REINCORPORAR' });
    fixture.detectChanges();
    expect(vista.textContent).toContain('Resolución registrada');
  });

  it('informa un cierre rechazado sin mostrar un acuse', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar('hemovigilancia');
    llenar(1, 'uid', uid); llenar(1, 'resolucion', 'Resultado de la revisión'); enviar(1);
    http.expectOne(`/api/personal/hemovigilancia/reportes/${uid}/cierre`).flush(null, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('conflicto');
    expect(vista.textContent).not.toContain('Reporte cerrado');
  });
});
