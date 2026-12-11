import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { LiberacionUrgentePersonal } from './liberacion-urgente-personal';

describe('Liberación urgente', () => {
  const uid = '12345678-1234-4234-8234-123456789012';
  const folio = `SOL-${uid.replaceAll('-', '')}`;
  beforeEach(() => TestBed.configureTestingModule({ imports: [LiberacionUrgentePersonal], providers: [
    provideHttpClient(), provideHttpClientTesting(), { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({ folio, unidad: uid }) } } },
  ] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('separa la autorización, maneja el rechazo y solo muestra un despacho confirmado', () => {
    const fixture = TestBed.createComponent(LiberacionUrgentePersonal);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/personal/sesion').flush({ roles: [], capacidades: ['autorizar-liberacion-urgente'], tokenCsrf: 'prueba' });
    fixture.detectChanges();
    const vista: HTMLElement = fixture.nativeElement;
    expect(vista.querySelectorAll('form')).toHaveLength(1);
    const consulta = vista.querySelector('input')!;
    consulta.value = uid; consulta.dispatchEvent(new Event('input'));
    vista.querySelector('form')!.dispatchEvent(new Event('submit'));
    const detalle = { uid, folioSolicitud: folio, estado: 'pendiente_autorizacion', unidades: [uid] };
    const ruta = `/api/personal/liberaciones-anticipadas/${uid}`;
    http.expectOne(ruta).flush(detalle);
    fixture.detectChanges();
    vista.querySelector<HTMLButtonElement>('button[type="button"]')!.click();
    const rechazo = http.expectOne(`${ruta}/autorizacion`);
    expect(rechazo.request.headers.get('X-BS-CSRF')).toBe('prueba');
    rechazo.flush(null, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(vista.querySelector('[role="alert"]')?.textContent).toContain('conflicto');
    vista.querySelector<HTMLButtonElement>('button[type="button"]')!.click();
    http.expectOne(`${ruta}/autorizacion`).flush({ ...detalle, estado: 'despachada', folioEntrega: 'ENT-TEST' });
    fixture.detectChanges();
    expect(vista.textContent).toContain('ENT-TEST');
    expect(vista.querySelector('button[type="button"]')).toBeNull();
  });
});
