# TAHI_BancoSangre

Sistema de gestión y procesos del área de banco de sangre.

## Fase 1

La API ASP.NET Core .NET 10 incluye los cinco casos prioritarios de fase 1. La solución separa Dominio, Aplicación, Infraestructura y API. Los casos usan CQRS, MediatR y adaptadores en memoria con datos ficticios. La demostración se habilita en Development y restringe las operaciones al equipo local. Los datos se reinician al detener la API.

### Ejecución local

Ejecuta desde la raíz con el SDK .NET 10.

```powershell
dotnet run --project TAHI_BancoSangre --no-launch-profile -- --environment Development --urls http://localhost:5080
```

### Casos disponibles en la API

Las operaciones de prueba están bajo `http://localhost:5080/api/demo`. La interfaz Angular queda para una fase posterior.

| Caso | Operación | Datos de prueba |
|---|---|---|
| CU-02 | `POST /donadores` | JSON con `referencia` y `nombre` ficticios. Repetir la referencia con el mismo nombre devuelve el mismo UID. |
| CU-03 | `GET /donadores/{uid}/historial` | UID del registro o `50000000-0000-4000-8000-000000000001` para el registro de ejemplo. |
| CU-15 | `GET /inventario` | Filtros opcionales `componente` y `estado`. Estados disponibles para la consulta: `disponible`, `reservada` y `bloqueada`. |
| CU-21 | `POST /solicitudes` | JSON con `uidSolicitudOrigen`, `uidPaciente`, `componente`, `cantidad`, `prioridad` y `uidTriage` opcional. |
| CU-22 | `GET /solicitudes/{folio}` | Folio devuelto por CU-21 e identidad del mismo servicio simulado. |

CU-21 y CU-22 requieren la cabecera `X-Servicio-Simulado` con uno de estos valores: `urgencias`, `quirofano` o `piso-hospitalario`. Reenviar el mismo contenido devuelve el folio original. Si cambia el contenido con el mismo ID, la API devuelve `409`. Si otro módulo consulta ese folio, devuelve `404`.

### Comprobaciones

```powershell
dotnet test TAHI_BancoSangre.sln --configuration Release --collect:"XPlat Code Coverage"
```

Los workflows reutilizables se activan con pull requests hacia `develop`. Compilan y prueban la API y Angular. La publicación .NET produce un artefacto de CI.

## Documentación del equipo

- [Arquitectura interna de la API](docs/arquitectura-api.md)
- [Contratos iniciales con módulos hospitalarios y Almacén](docs/contratos-iniciales.md)
- [Contrato OpenAPI de Banco de Sangre](docs/banco-sangre.openapi.yml)
- [Contrato OpenAPI propuesto para Almacén](docs/almacen.openapi.yml)

CQRS, consultas con MediatR, réplica de lectura y auditoría de código son requisitos. SOLID, Clean Code y las condiciones de seguridad se aplican a cada entrega. El contexto distingue los acuerdos técnicos de los puntos pendientes con otros módulos y del diseño de infraestructura.

Docker es el entorno previsto para SQL Server y para los componentes de la aplicación. La topología de SQL Server, la réplica, los volúmenes y las conexiones siguen sujetos a la decisión de infraestructura. La demostración actual usa almacenamiento local en memoria.
