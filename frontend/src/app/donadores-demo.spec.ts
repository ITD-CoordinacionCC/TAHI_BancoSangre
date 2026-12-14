import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute } from '@angular/router';
import { DonadoresDemo } from './donadores-demo';

describe('Demostración de donadores', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  beforeEach(() => TestBed.configureTestingModule({ imports: [DonadoresDemo], providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  function iniciar() {
    const fixture = TestBed.createComponent(DonadoresDemo), http = TestBed.inject(HttpTestingController);
    fixture.detectChanges(); const vista: HTMLElement = fixture.nativeElement;
    function llenar(nombre: string, valor: string) {
      const campo = vista.querySelector<HTMLInputElement>(`[formControlName="${nombre}"]`)!;
      campo.value = valor; campo.dispatchEvent(new Event('input')); fixture.detectChanges();
    }
    function enviar(indice: number) { vista.querySelectorAll('form')[indice].dispatchEvent(new Event('submit')); fixture.detectChanges(); }
    return { fixture, http, vista, llenar, enviar };
  }
  it('registra y consulta el historial con datos ficticios', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar('referencia', 'PRUEBA-01'); llenar('nombre', 'Donador de prueba'); enviar(0);
    const req = http.expectOne('/api/demo/donadores');
    expect(req.request.body).toEqual({ referencia: 'PRUEBA-01', nombre: 'Donador de prueba' });
    req.flush({ uid, referencia: 'PRUEBA-01', nombre: 'Donador de prueba' }); fixture.detectChanges();
    expect(vista.textContent).toContain(uid);
    enviar(1);
    http.expectOne(`/api/demo/donadores/${uid}/historial`).flush({ donador: { uid, referencia: 'PRUEBA-01', nombre: 'Donador de prueba' }, eventos: [] });
    fixture.detectChanges(); expect(vista.textContent).toContain('No hay eventos registrados');
  });
  it('informa si la referencia ya tiene otro nombre', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar('referencia', 'PRUEBA-01'); llenar('nombre', 'Donador de prueba'); enviar(0);
    http.expectOne('/api/demo/donadores').flush(null, { status: 409, statusText: 'Conflict' }); fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('otro nombre');
  });
  it('registra una evaluación y luego una extracción ficticia', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    llenar('referencia', 'PRUEBA-01'); llenar('nombre', 'Donador de prueba'); enviar(0);
    http.expectOne('/api/demo/donadores').flush({ uid, referencia: 'PRUEBA-01', nombre: 'Donador de prueba' }); fixture.detectChanges();
    enviar(2);
    const evaluacion = http.expectOne(`/api/demo/donadores/${uid}/evaluaciones`);
    expect(evaluacion.request.body).toEqual({ decision: 'ELIGIBLE', motivo: null });
    evaluacion.flush({ evaluacionUid: uid }); fixture.detectChanges();
    llenar('inicio', '2020-01-02T12:00'); llenar('fin', '2020-01-02T12:30'); enviar(3);
    const extraccion = http.expectOne(`/api/demo/donadores/${uid}/extracciones`);
    expect(extraccion.request.body.evaluacionUid).toBe(uid);
    expect(extraccion.request.body.resultado).toBe('COMPLETED');
    extraccion.flush({ extraccionUid: uid }); fixture.detectChanges();
    expect(vista.textContent).toContain('Extracción ficticia registrada');
  });
  it('exige incidencia y destino para extracción incompleta', () => {
    const { http, vista, llenar, enviar } = iniciar();
    const form = vista.querySelectorAll('form')[3];
    const donador = form.querySelector<HTMLInputElement>('[formControlName="donadorUid"]')!;
    donador.value = uid; donador.dispatchEvent(new Event('input'));
    llenar('evaluacionUid', uid); llenar('inicio', '2020-01-02T12:00'); llenar('fin', '2020-01-02T12:30');
    const resultado = form.querySelector<HTMLSelectElement>('[formControlName="resultado"]')!;
    resultado.value = 'INCOMPLETE'; resultado.dispatchEvent(new Event('change')); enviar(3);
    http.expectNone(r => r.url.endsWith('/extracciones'));
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('incidencia y destino');
  });
  it('registra una muestra y su resultado de laboratorio ficticio', () => {
    const { fixture, http, vista, llenar, enviar } = iniciar();
    const muestra = vista.querySelectorAll('form')[4];
    const donacion = muestra.querySelector<HTMLInputElement>('[formControlName="donacionUid"]')!;
    donacion.value = uid; donacion.dispatchEvent(new Event('input'));
    const campoUid = muestra.querySelector<HTMLInputElement>('[formControlName="muestraUid"]')!;
    campoUid.value = uid; campoUid.dispatchEvent(new Event('input'));
    llenar('fecha', '2020-01-02T12:00'); enviar(4);
    const peticion = http.expectOne('/api/demo/laboratorio/muestras');
    expect(peticion.request.headers.get('X-Servicio-Simulado')).toBe('banco-sangre');
    expect(peticion.request.body.origenUid).toBe(uid);
    peticion.flush({ uid }); fixture.detectChanges();
    llenar('prueba', 'DEMO_ABO');
    const campoResultado = vista.querySelectorAll('form')[5].querySelector<HTMLSelectElement>('[formControlName="resultado"]')!;
    campoResultado.value = 'O'; campoResultado.dispatchEvent(new Event('change')); enviar(5);
    const resultado = http.expectOne(`/api/demo/laboratorio/muestras/${uid}/resultados`);
    expect(resultado.request.body.prueba).toBe('DEMO_ABO');
    expect(resultado.request.body.resultado).toBe('O');
    resultado.flush({ uid }); fixture.detectChanges();
    expect(vista.textContent).toContain('No habilita unidades automáticamente');
  });
  it('ofrece opciones distintas para grupo ABO y factor Rh', () => {
    const { vista, llenar } = iniciar();
    llenar('prueba', 'DEMO_ABO');
    let seleccion = vista.querySelectorAll('form')[5].querySelector<HTMLSelectElement>('[formControlName="resultado"]')!;
    expect(Array.from(seleccion.options).map(opcion => opcion.value)).toEqual(['', 'O', 'A', 'B', 'AB']);
    llenar('prueba', 'DEMO_RH');
    seleccion = vista.querySelectorAll('form')[5].querySelector<HTMLSelectElement>('[formControlName="resultado"]')!;
    expect(Array.from(seleccion.options).map(opcion => opcion.value)).toEqual(['', 'POS', 'NEG']);
  });
});

describe('Donadores del personal', () => {
  beforeEach(() => TestBed.configureTestingModule({ imports: [DonadoresDemo], providers: [
    provideHttpClient(), provideHttpClientTesting(), { provide: ActivatedRoute, useValue: { snapshot: { data: { personal: true } } } },
  ] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('registra al donador en la API autenticada con CSRF', () => {
    const fixture = TestBed.createComponent(DonadoresDemo);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['gestion-donadores'], tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    for (const [nombre, valor] of [['referencia', 'REG-1'], ['nombre', 'Persona de prueba']]) {
      const campo = vista.querySelector<HTMLInputElement>(`[formControlName="${nombre}"]`)!;
      campo.value = valor;
      campo.dispatchEvent(new Event('input'));
    }
    vista.querySelector('form')!.dispatchEvent(new Event('submit'));
    const req = http.expectOne('/api/personal/donadores');
    expect(req.request.headers.get('X-BS-CSRF')).toBe('prueba');
    req.flush({ uid: '12345678-1234-4234-8234-123456789012', referencia: 'REG-1', nombre: 'Persona de prueba' });
    fixture.detectChanges();
    expect(vista.textContent).toContain('Persona de prueba');
    expect(vista.textContent).not.toContain('Registrar evaluación');
  });
});
