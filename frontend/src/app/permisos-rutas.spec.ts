import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter } from '@angular/router';
import { firstValueFrom, of } from 'rxjs';
import { SesionPersonal, requiereAlgunaCapacidad, requiereCapacidad } from './sesion-personal';

describe('Acceso a rutas del personal', () => {
  function comprobar(capacidades: string[], requeridas: string[]) {
    TestBed.configureTestingModule({ providers: [provideRouter([]), {
      provide: SesionPersonal,
      useValue: { resuelta: of({ roles: [], capacidades, tokenCsrf: 'prueba' }) },
    }] });
    const guardia = requeridas.length === 1 ? requiereCapacidad(requeridas[0]) : requiereAlgunaCapacidad(requeridas);
    return TestBed.runInInjectionContext(() => firstValueFrom(guardia({} as never, {} as never) as never));
  }
  it('permite la navegación solo cuando existe la capacidad', async () => {
    expect(await comprobar(['despacho'], ['despacho'])).toBe(true);
  });
  it('deniega la navegación sin capacidad autorizada', async () => {
    expect(await comprobar(['consulta-inventario'], ['despacho'])).toBeInstanceOf(UrlTree);
    expect(TestBed.inject(Router)).toBeTruthy();
  });
  it('permite requisiciones si la cuenta puede confirmar aunque no pueda preparar', async () => {
    expect(await comprobar(['confirmar-requisicion'], ['preparar-requisicion', 'confirmar-requisicion'])).toBe(true);
  });
});
