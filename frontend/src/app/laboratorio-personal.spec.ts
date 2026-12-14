import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { LaboratorioPersonal } from './laboratorio-personal';

describe('Laboratorio del personal', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  beforeEach(() => TestBed.configureTestingModule({ imports: [LaboratorioPersonal],
    providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  function iniciar() {
    const fixture = TestBed.createComponent(LaboratorioPersonal);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['registrar-laboratorio'], tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    function llenar(formulario: number, nombre: string, valor: string) {
      const campo = vista.querySelectorAll('form')[formulario].querySelector<HTMLInputElement>(`[formControlName="${nombre}"]`)!;
      campo.value = valor;
      campo.dispatchEvent(new Event('input'));
    }
    function enviar(indice: number) {
      vista.querySelectorAll('form')[indice].dispatchEvent(new Event('submit'));
      fixture.detectChanges();
    }
    return { fixture, http, vista, llenar, enviar };
  }

  it('reintenta con el mismo UID y utiliza el UID confirmado para el resultado', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    const folio = `SOL-${uid.replaceAll('-', '')}`;
    llenar(0, 'origenUid', folio); llenar(0, 'tipo', 'PRUEBA'); llenar(0, 'fecha', '2026-01-01T10:00');
    const url = '/api/personal/laboratorio/muestras';
    enviar(0);
    const primera = http.expectOne(url);
    expect(primera.request.headers.get('X-BS-CSRF')).toBe('prueba');
    expect(primera.request.body.folio).toBe(folio);
    primera.flush(null, { status: 503, statusText: 'Unavailable' });
    enviar(0);
    const segunda = http.expectOne(url);
    expect(segunda.request.body).toEqual(primera.request.body);
    segunda.flush({ uid: segunda.request.body.uid });
    fixture.detectChanges();
    expect(vista.querySelector<HTMLInputElement>('[formControlName="uid"]')?.value).toBe(segunda.request.body.uid);
  });

  it('rechaza una corrección sin motivo y muestra un conflicto sin acuse', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    const url = `/api/personal/laboratorio/muestras/${uid}/resultados`;
    llenar(1, 'uid', uid); llenar(1, 'prueba', 'PRUEBA'); llenar(1, 'resultado', 'VALIDO');
    llenar(1, 'sustituyeUid', uid); enviar(1);
    http.expectNone(url);
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('motivo');
    llenar(1, 'motivo', 'Corrección de prueba'); enviar(1);
    const req = http.expectOne(url);
    expect(req.request.body.sustituyeUid).toBe(uid);
    req.flush(null, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('conflicto');
    expect(vista.textContent).not.toContain('Resultado registrado');
  });
});
