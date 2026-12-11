import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SolicitudesPersonal } from './solicitudes-personal';

describe('Bandeja del personal', () => {
  const colaUrl = '/api/personal/solicitudes/pendientes';
  const folio = 'SOL-10000000000040008000000000000001';
  const segundoFolio = 'SOL-10000000000040008000000000000002';
  const revisionUrl = `/api/personal/solicitudes/${folio}/revision`;
  const solicitudes = [
    { folio, componente: 'ERITROCITOS', prioridad: 'URGENTE', recibidaEn: '2026-12-11T16:00:00Z', pendientesDeEntrega: 2 },
    { folio: segundoFolio, componente: 'PLAQUETAS', prioridad: 'NORMAL', recibidaEn: '2026-12-11T17:00:00Z', pendientesDeEntrega: 1 },
  ];

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [SolicitudesPersonal],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  function cargar(capacidades: string[]) {
    const fixture = TestBed.createComponent(SolicitudesPersonal);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ capacidades, roles: [], tokenCsrf: 'csrf-ficticio' });
    http.expectOne(colaUrl).flush(solicitudes);
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;

    function rellenar(selector: string, valor: string, evento: string) {
      const campo = vista.querySelector<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>(selector)!;
      campo.value = valor;
      campo.dispatchEvent(new Event(evento));
      fixture.detectChanges();
    }

    function abrirRevision() {
      vista.querySelector<HTMLButtonElement>(`button[aria-label="Revisar ${folio}"]`)!.click();
      fixture.detectChanges();
    }

    return {
      fixture, http, vista, rellenar, abrirRevision,
      enviar() {
        vista.querySelector('form')!.dispatchEvent(new Event('submit'));
        fixture.detectChanges();
      },
    };
  }

  it('filtra la bandeja localmente y no muestra revisión a una cuenta de consulta', () => {
    const { http, vista, rellenar } = cargar(['trazabilidad']);
    expect(vista.querySelectorAll('tbody tr')).toHaveLength(2);
    expect(vista.querySelector('button[aria-label^="Revisar"]')).toBeNull();
    rellenar('input[type="search"]', 'plaquetas', 'input');
    expect(vista.querySelectorAll('tbody tr')).toHaveLength(1);
    expect(vista.querySelector('tbody')?.textContent).toContain(segundoFolio);
    http.expectNone(colaUrl);
  });

  it('bloquea una revisión incompleta y una referencia de Triage inválida', () => {
    const { http, vista, rellenar, abrirRevision, enviar } = cargar(['trazabilidad', 'revision-clinica']);
    abrirRevision();
    rellenar('[formControlName="triageUid"]', 'sin-uid', 'input');
    enviar();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('UID válido');
    http.expectNone(revisionUrl);
  });

  it('envía la revisión con CSRF, evita envíos simultáneos y actualiza al guardar', () => {
    const { fixture, http, vista, rellenar, abrirRevision, enviar } = cargar(['trazabilidad', 'revision-clinica']);
    abrirRevision();
    rellenar('[formControlName="decision"]', 'PEDIR_CORRECCION', 'change');
    rellenar('[formControlName="motivo"]', ' Faltan datos ', 'input');
    enviar();
    const primera = http.expectOne(revisionUrl);
    expect(primera.request.method).toBe('POST');
    expect(primera.request.headers.get('X-BS-CSRF')).toBe('csrf-ficticio');
    expect(primera.request.body).toMatchObject({
      decision: 'PEDIR_CORRECCION', prioridad: 'URGENTE', motivo: 'Faltan datos',
      operacionUid: expect.stringMatching(/^[a-f0-9-]{36}$/i),
    });
    enviar();
    http.expectNone(revisionUrl);
    primera.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne(colaUrl).flush([solicitudes[1]]);
    fixture.detectChanges();
    expect(vista.textContent).toContain('Revisión registrada');
    expect(vista.querySelector('form')).toBeNull();
  });

  it('conserva el UID al reintentar los mismos datos tras una respuesta incierta', () => {
    const { fixture, http, vista, rellenar, abrirRevision, enviar } = cargar(['trazabilidad', 'revision-clinica']);
    abrirRevision();
    rellenar('[formControlName="decision"]', 'RECHAZAR', 'change');
    rellenar('[formControlName="motivo"]', 'Motivo de prueba', 'input');
    enviar();
    const primerEnvio = http.expectOne(revisionUrl);
    primerEnvio.flush(null, { status: 503, statusText: 'Unavailable' });
    enviar();
    const reintento = http.expectOne(revisionUrl);
    expect(reintento.request.body.operacionUid).toBe(primerEnvio.request.body.operacionUid);
    reintento.flush(null, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('Actualiza la bandeja');
  });

  it('muestra el límite de peticiones si el servidor responde 429', () => {
    const { fixture, http, vista } = cargar(['trazabilidad']);
    vista.querySelector<HTMLButtonElement>('.vista-cabecera button')!.click();
    http.expectOne(colaUrl).flush(null, { status: 429, statusText: 'Too Many Requests' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('límite de peticiones');
  });
});
