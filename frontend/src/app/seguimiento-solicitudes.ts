import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { Subject, catchError, map, of, startWith, switchMap } from 'rxjs';
import { BancoSangreApi, ConsultaSolicitud, MODULOS, Modulo, Solicitud, describirError } from './banco-sangre-api';

type Resultado =
  | { estado: 'inicial' }
  | { estado: 'consultando' }
  | { estado: 'error'; mensaje: string }
  | { estado: 'listo'; solicitud: Solicitud; modulo: Modulo };

const ETIQUETAS_ESTADO: Record<string, string> = {
  recibida: 'Recibida',
  en_revision: 'En revisión',
  requiere_correccion: 'Requiere corrección',
  rechazada: 'Rechazada',
  en_atencion: 'En atención',
  entregada: 'Entregada',
  cancelada: 'Cancelada',
};

@Component({
  selector: 'app-seguimiento-solicitudes',
  imports: [ReactiveFormsModule],
  templateUrl: './seguimiento-solicitudes.html',
})
export class SeguimientoSolicitudes {
  private readonly api = inject(BancoSangreApi);
  private readonly consultas = new Subject<ConsultaSolicitud | null>();

  protected readonly modulos = MODULOS;
  protected readonly resultado = signal<Resultado>({ estado: 'inicial' });
  protected readonly folioInvalido = signal(false);
  protected readonly formulario = new FormGroup({
    modulo: new FormControl<Modulo>('urgencias', { nonNullable: true }),
    folio: new FormControl('', { nonNullable: true }),
  });

  constructor() {
    this.consultas.pipe(
      switchMap(consulta => consulta === null ? of<Resultado>({ estado: 'inicial' })
        : this.api.solicitud(consulta).pipe(
          map((solicitud): Resultado => ({ estado: 'listo', solicitud, modulo: consulta.modulo })),
          startWith<Resultado>({ estado: 'consultando' }),
          catchError((error: unknown) => of<Resultado>({ estado: 'error', mensaje: describirError(error, 'solicitud') })),
        )),
      takeUntilDestroyed(inject(DestroyRef)),
    ).subscribe(resultado => this.resultado.set(resultado));
  }

  protected consultar(): void {
    const { folio, modulo } = this.formulario.getRawValue();
    const limpio = folio.trim();
    const valido = /^SOL-[a-f0-9]{32}$/i.test(limpio);
    this.folioInvalido.set(!valido);
    this.consultas.next(valido ? { folio: `SOL-${limpio.slice(4).toLowerCase()}`, modulo } : null);
  }

  protected estadoLegible(estado: string): string {
    return Object.hasOwn(ETIQUETAS_ESTADO, estado) ? ETIQUETAS_ESTADO[estado] : estado;
  }

  protected moduloLegible(modulo: Modulo): string {
    return MODULOS.find(opcion => opcion.codigo === modulo)?.nombre ?? modulo;
  }
}
