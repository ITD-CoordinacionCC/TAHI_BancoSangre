# TAHI_BancoSangre

Sistema de gestión y procesos del área de banco de sangre.

## Estado actual

La solución incluye una API ASP.NET Core con .NET 10, una interfaz Angular y persistencia en SQL Server. Separa Dominio, Aplicación, Infraestructura y API, y usa CQRS y MediatR. Permite gestionar donadores, inventario, solicitudes, laboratorio, suministro e integración con otros módulos. El acceso del personal y de los servicios se integra con Seguridad (SEG).

La configuración local puede usar SQL Server, una réplica de lectura para estadísticas y datos ficticios. La disponibilidad, las reservas y los despachos se comprueban en la primaria. Para configurar persistencia, migraciones, caducidad y réplica consulta la [guía de base de datos](database/README.md); para permisos y contratos, consulta la [guía de integración](docs/integracion-fase5.md). Los protocolos y credenciales de laboratorio no representan una autorización clínica ni la configuración de producción.

Los ejemplos siguientes describen las rutas de demostración de las primeras fases. Son independientes de la interfaz Angular y emplean identidades simuladas; no son las rutas de integración hospitalaria autenticadas.

## Demostración de fases iniciales

### Ejecución local

Ejecuta desde la raíz con el SDK .NET 10.

```powershell
dotnet run --project TAHI_BancoSangre --no-launch-profile -- --environment Development --urls http://localhost:5080
```

### Casos disponibles en la API

Las operaciones de demostración están bajo `http://localhost:5080/api/demo`. La interfaz Angular se encuentra en `frontend` y usa las rutas autenticadas de personal cuando está configurada con SEG.

| Caso | Operación | Datos de prueba |
|---|---|---|
| CU-02 | `POST /donadores` | JSON con `referencia` y `nombre` ficticios. Repetir la referencia con el mismo nombre devuelve el mismo UID. |
| CU-03 | `GET /donadores/{uid}/historial` | UID del registro o `50000000-0000-4000-8000-000000000001` para el registro de ejemplo. |
| CU-15 | `GET /inventario` | Filtros opcionales `componente` y `estado`. Estados de consulta: `disponible`, `reservada`, `bloqueada`, `pendienteLiberacion` y `entregada`. |
| CU-11 | `POST /inventario/ingresos` | JSON con `uid`, `componente`, `ubicacion` y `caducidad` (fecha y hora con zona), y `grupo` y `rh` opcionales. La unidad se registra como `pendienteLiberacion` y queda fuera de disponibilidad. Un UID repetido devuelve `409`. |
| CU-21 | `POST /solicitudes` | JSON con `uidSolicitudOrigen`, `uidPaciente`, `componente`, `cantidad`, `prioridad` y `uidTriage` opcional. |
| CU-22 | `GET /solicitudes/{folio}` | Folio devuelto por CU-21 e identidad del mismo servicio simulado. |

CU-21 y CU-22 requieren la cabecera `X-Servicio-Simulado` con uno de estos valores: `urgencias`, `quirofano` o `piso-hospitalario`. Reenviar el mismo contenido devuelve el folio original. Si cambia el contenido con el mismo ID, la API devuelve `409`. Si otro módulo consulta ese folio, devuelve `404`.

### Probar el primer recorrido

Con la API ejecutándose en Development, abre otra terminal PowerShell y usa solo datos ficticios:

```powershell
$api = 'http://localhost:5080/api/demo'
$donador = @{ referencia = 'EJEMPLO-01'; nombre = 'Persona ficticia' } | ConvertTo-Json
$registro = Invoke-RestMethod -Method Post -Uri "$api/donadores" -ContentType 'application/json' -Body $donador
Invoke-RestMethod -Uri "$api/donadores/$($registro.uid)/historial"

$unidad = @{ uid = [guid]::NewGuid().ToString(); componente = 'PLASMA_FRESCO_CONGELADO'; ubicacion = 'A1'; caducidad = '2027-12-31T12:00:00Z' } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "$api/inventario/ingresos" -ContentType 'application/json' -Body $unidad
Invoke-RestMethod -Uri "$api/inventario?estado=pendienteLiberacion"

$solicitud = @{ uidSolicitudOrigen = [guid]::NewGuid().ToString(); uidPaciente = [guid]::NewGuid().ToString(); componente = 'PLASMA_FRESCO_CONGELADO'; cantidad = 2; prioridad = 'URGENTE' } | ConvertTo-Json
$cabecera = @{ 'X-Servicio-Simulado' = 'quirofano' }
$acuse = Invoke-RestMethod -Method Post -Uri "$api/solicitudes" -Headers $cabecera -ContentType 'application/json' -Body $solicitud
Invoke-RestMethod -Uri "$api/solicitudes/$($acuse.folio)" -Headers $cabecera
```

El folio confirma recepción, no una reserva ni una entrega. Este ejemplo no vincula donación, unidad y paciente; cada recorrido demuestra su propia operación. La cabecera es solo una simulación. Si se usa el adaptador en memoria, sus datos desaparecen al detener la API; con SQL configurado, los datos persisten. No utilizar esta demostración con datos reales.

## Fase 3

El recorrido local de suministro registra adicionales, consulta disponibilidad, libera o bloquea unidades, registra cruces simulados, administra reservas y conserva el folio de entrega al reintentar un despacho. Disponibilidad considera unidades vigentes con estado disponible. Se puede filtrar por componente, grupo y Rh.

El solicitante utiliza su módulo simulado para acceder a su folio y sus entregas. El valor `banco-sangre` en `X-Servicio-Simulado` identifica al operador de la demo para las operaciones bajo `/api/demo/suministro`. El operador registra de forma explícita la liberación, la incidencia y el resultado ficticio de cruce. El adaptador en memoria usa un bloqueo compartido; con SQL Server la exclusión de reservas simultáneas se aplica en la base primaria.

### Demostrar bloqueo, reemplazo y entrega

Con la API local ejecutándose, usa PowerShell 7. La unidad A se bloquea después de reservarse. La unidad B se reserva como reemplazo.

```powershell
$api = 'http://localhost:5080/api/demo'
$quirofano = @{ 'X-Servicio-Simulado' = 'quirofano' }
$operador = @{ 'X-Servicio-Simulado' = 'banco-sangre' }

function Enviar($ruta, $cabecera, $datos) {
    Invoke-RestMethod -Method Post -Uri "$api$ruta" -Headers $cabecera -ContentType 'application/json' -Body ($datos | ConvertTo-Json)
}

$original = Enviar '/solicitudes' $quirofano @{
    uidSolicitudOrigen = [guid]::NewGuid(); uidPaciente = [guid]::NewGuid()
    componente = 'PLAQUETAS'; cantidad = 1; prioridad = 'NORMAL'
}
$adicional = Enviar "/solicitudes/$($original.folio)/adicionales" $quirofano @{
    uidSolicitudOrigen = [guid]::NewGuid(); componente = 'PLAQUETAS'; cantidad = 1; prioridad = 'URGENTE'
}
$folio = $adicional.folio
$ruta = "/suministro/solicitudes/$folio"
$unidadA = [guid]::NewGuid()
$unidadB = [guid]::NewGuid()
foreach ($unidad in @($unidadA, $unidadB)) {
    Enviar '/inventario/ingresos' $operador @{
        uid = $unidad; componente = 'PLAQUETAS'; ubicacion = 'DEMO'; grupo = 'O'; rh = 'POSITIVO'
        caducidad = (Get-Date).ToUniversalTime().AddDays(1).ToString('o')
    } | Out-Null
    Enviar "/suministro/unidades/$unidad/liberacion" $operador @{ responsable = 'Operador ficticio' } | Out-Null
}
Invoke-RestMethod "$api/disponibilidad?componente=PLAQUETAS&grupo=O&rh=POSITIVO" -Headers $quirofano

$cruce = @{ uidMuestra = [guid]::NewGuid(); compatible = $true; responsable = 'Operador ficticio' }
Enviar "$ruta/unidades/$unidadA/cruce" $operador $cruce
Enviar "$ruta/reservas/$unidadA" $operador @{}
Enviar "/suministro/unidades/$unidadA/bloqueo" $operador @{ motivo = 'Incidencia ficticia de refrigeración' }
Invoke-RestMethod "$api/solicitudes/$folio" -Headers $quirofano

$intento = Invoke-WebRequest -Method Post -Uri "$api$ruta/entregas" -Headers $operador -ContentType 'application/json' -SkipHttpErrorCheck -Body (@{
    uidOperacionOrigen = [guid]::NewGuid(); unidades = @($unidadA)
} | ConvertTo-Json)
$intento.StatusCode # 409

Enviar "$ruta/unidades/$unidadB/cruce" $operador $cruce
Enviar "$ruta/reservas/$unidadB" $operador @{}
$despacho = @{ uidOperacionOrigen = [guid]::NewGuid(); unidades = @($unidadB) }
$entrega = Enviar "$ruta/entregas" $operador $despacho
Enviar "$ruta/entregas" $operador $despacho # Mismo folio de entrega
Invoke-RestMethod "$api/entregas/$($entrega.folioEntrega)" -Headers $quirofano
Invoke-RestMethod "$api/solicitudes/$folio" -Headers $quirofano
```

Después del bloqueo, el adicional muestra cero reservadas y una pendiente. Al despachar B, muestra una entregada y cero pendientes. El reintento conserva el mismo folio con la misma unidad.

### Comprobaciones

```powershell
dotnet test TAHI_BancoSangre.sln --configuration Release --collect:"XPlat Code Coverage"
```

Los workflows reutilizables se activan con pull requests hacia `develop`. Compilan y prueban la API y Angular. La publicación .NET produce un artefacto de CI.

## Documentación del equipo

La [guía de persistencia de fase 4](database/README.md) describe la configuración local y el alcance del adaptador SQL Server.

- [Arquitectura interna de la API](docs/arquitectura-api.md)
- [Contratos iniciales con módulos hospitalarios y Almacén](docs/contratos-iniciales.md)
- [Contrato OpenAPI de Banco de Sangre](docs/banco-sangre.openapi.yml)
- [Recorridos de demostración](docs/inventario-demo.openapi.yml)
- [Contrato OpenAPI propuesto para Almacén](docs/almacen.openapi.yml)

CQRS, consultas con MediatR, réplica de lectura y auditoría de código son requisitos. SOLID, Clean Code y las condiciones de seguridad se aplican a cada entrega. El contexto distingue los acuerdos técnicos de los puntos pendientes con otros módulos y del diseño de infraestructura.

Con la conexión de SQL Server configurada, la demostración local comparte persistencia entre donadores, inventario, solicitudes y suministro. La réplica de lectura requiere configuración y verificación en cada entorno.
