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
