import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SeguimientoSolicitudes } from './seguimiento-solicitudes';

describe('Seguimiento de solicitudes', () => {
  const folio = 'SOL-a0000000000040008000000000000001';
  const ruta = `/api/demo/solicitudes/${folio}`;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [SeguimientoSolicitudes],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  function prepararConsulta() {
    const fixture = TestBed.createComponent(SeguimientoSolicitudes);
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    const modulo = vista.querySelector('select')!;
    modulo.value = 'quirofano';
    modulo.dispatchEvent(new Event('change'));
    return {
      fixture,
      vista,
      enviar(valor: string) {
        const entrada = vista.querySelector('input')!;
        entrada.value = valor;
        entrada.dispatchEvent(new Event('input'));
        vista.querySelector('form')!.dispatchEvent(new Event('submit'));
      },
    };
  }

  it('consulta por módulo y muestra el saldo y las entregas; el motivo se muestra como texto', () => {
    const { fixture, vista, enviar } = prepararConsulta();
    enviar(` ${folio.toUpperCase()} `);
    const solicitud = TestBed.inject(HttpTestingController).expectOne(ruta);
    expect(solicitud.request.method).toBe('GET');
    expect(solicitud.request.headers.get('X-Servicio-Simulado')).toBe('quirofano');
    solicitud.flush({
      folio, estado: 'en_atencion', solicitadas: 2, reservadas: 1, entregadas: 1,
      pendientesDeEntrega: 1, canceladas: 0, motivo: '<img src=x onerror=alert(1)>',
      entregas: [{ folioEntrega: 'ENT-01', unidades: ['UID-01'] }],
    });
    fixture.detectChanges();
    expect(vista.textContent).toContain('En atención');
    expect(vista.textContent).toContain('ENT-01');
    expect(vista.textContent).toContain('UID-01');
    expect(vista.querySelectorAll('.metricas dd')[3]?.textContent).toBe('1');
    expect(vista.textContent).toContain('<img src=x onerror=alert(1)>');
    expect(vista.querySelector('img')).toBeNull();
  });

  it('señala un folio inválido sin consultar la API', () => {
    const { fixture, vista, enviar } = prepararConsulta();
    enviar('sin-folio');
    TestBed.inject(HttpTestingController).expectNone(() => true);
    fixture.detectChanges();
    expect(vista.querySelector('input')?.getAttribute('aria-invalid')).toBe('true');
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('32 caracteres');
  });

  it('muestra un mensaje cuando el folio no está disponible para el módulo', () => {
    const { fixture, vista, enviar } = prepararConsulta();
    enviar(folio);
    TestBed.inject(HttpTestingController).expectOne(ruta).flush(null, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('No se encontró el folio');
    expect(vista.querySelector('article')).toBeNull();
  });
});
