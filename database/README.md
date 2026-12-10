# Fase 4 | SQL Server

## Preparar la base de desarrollo

Los scripts se aplican en orden numérico. Ejecuta `001_Create_BancoSangreDb.sql` al crear una base de desarrollo. Para una base que ya tiene el esquema inicial, ejecuta `002` a `009`. Con `sqlcmd`, usa `-b` para detener el proceso al primer error.

Para Docker, configura `MSSQL_SA_PASSWORD` en una copia local de `.env.example` fuera del repositorio. Desde esta carpeta, inicia SQL Server y aplica los scripts. El paso `schema` corresponde a una base nueva.

```powershell
$archivo = "$env:LOCALAPPDATA\BancoSangre\dev.env"
docker compose --env-file $archivo up -d --wait sqlserver
docker compose --env-file $archivo run --rm schema
docker compose --env-file $archivo run --rm migraciones
```

## Conectar la API

Configura estos valores con secretos de usuario o variables de entorno locales. El servidor Docker es `localhost,14333`. Para una instancia nativa usa el nombre de tu instancia.

| Variable de entorno | Valor |
| --- | --- |
| `ConnectionStrings__BancoSangre` | Cadena de la primaria para `BancoSangreDb`. Usa un usuario de desarrollo miembro de `BancoSangreApplicationRole`. |
| `Persistencia__OperadorDemoUid` | GUID del operador ficticio de desarrollo. La API guarda este UID en evaluaciones y extracciones. |
| `ConnectionStrings__BancoSangreLectura` | Opcional. Cadena de la réplica de lectura para estadísticas. Si se omite, la consulta usa la primaria. |

El flujo se habilita en `Development` y conserva la restricción al equipo local y el límite de solicitudes de `/api/demo`. Las rutas nuevas de laboratorio, procesamiento y seguimiento requieren `X-Servicio-Simulado: banco-sangre`. El alta de hemovigilancia usa la misma cabecera con el módulo solicitante. La cabecera sirve para la demostración. La integración requiere autenticación del personal y de los servicios, autorización por identidad y configuración de la réplica.

## Rutas respaldadas por SQL Server

| Caso | Ruta |
| --- | --- |
| CU-02 | `POST /api/demo/donadores` con `referencia` y `nombre`. La referencia es única. Repetirla con el mismo nombre devuelve el UID original. Un nombre diferente produce conflicto. |
| CU-03 | `GET /api/demo/donadores/{uid}/historial`. Incluye las evaluaciones, extracciones y sus notas de incidencia. |
| CU-04 | `POST /api/demo/donadores/{uid}/evaluaciones` con `decision` y `motivo`. Las opciones son `ELIGIBLE`, `DEFERRED` e `INELIGIBLE`. Aporta un motivo al diferir o rechazar. |
| CU-05 | `POST /api/demo/donadores/{uid}/extracciones` con `evaluacionUid`, `resultado`, `inicio` y `fin`. Usa `COMPLETED`, `INCOMPLETE` o `STOPPED`. Si quedó incompleta o detenida, incluye `incidencia` y `destino`. |
| CU-06 | `POST /api/demo/laboratorio/muestras` con `uid`, `origen` (`donacion`, `unidad` o `solicitud`), `origenUid`, `tipo` y `fecha`. |
| CU-07 | `POST /api/demo/laboratorio/muestras/{uid}/resultados` con `prueba`, `resultado`, `valor` y `final`. Una corrección incluye `sustituyeUid` y `motivo`. La respuesta identifica las unidades relacionadas conocidas por SQL Server. |
| CU-08 | `POST /api/demo/inventario/unidades/{uid}/componentes` con `numero`, `componente`, `variante`, `versionPolitica`, `ubicacionUid` y `caducidad`. Crea un componente pendiente de análisis y conserva el vínculo con el origen. |
| CU-09 | `POST /api/demo/inventario/unidades/{uid}/bloqueos` con `codigo` y `motivo`. La vista de disponibilidad excluye la unidad y la respuesta incluye los UIDs de solicitudes con reserva activa. |
| CU-10 | `POST /api/demo/inventario/unidades/{uid}/liberacion` con `revisionUid`. Requiere una revisión aprobada y vigente para la versión de la unidad, grupo verificado, caducidad futura, política y ubicación activas, y ausencia de bloqueos y reservas. |
| CU-32 | `POST /api/demo/hemovigilancia/reportes` con `origenUid`, `tipo`, `descripcion` y las referencias disponibles en `solicitudUid`, `pacienteUid` y `unidades`. Valida las unidades contra las entregas del módulo. |
| CU-33 | `POST /api/demo/hemovigilancia/reportes/{uid}/seguimientos` con `hallazgos`, `acciones`, `pendiente` y `unidades` opcionales. Conserva el historial. |
| CU-34 | `POST /api/demo/hemovigilancia/reportes/{uid}/cierre` con `resolucion`. Requiere seguimiento resuelto. |
| CU-37 | `GET /api/demo/donadores/estadisticas?desde=2026-12-01T00:00:00Z&hasta=2027-01-01T00:00:00Z`. Cuenta donadores únicos con registro, evaluación o extracción en el periodo y devuelve conteos separados de evaluaciones y extracciones. El inicio se incluye y el fin se excluye. |

## Verificación e integración

El workflow del equipo ejecuta la suite de .NET y un job de integración con SQL Server en Docker. Desde la raíz, compila en Release y ejecuta `./database/checks/Verify-Fase4.ps1` para usar SQL Server nativo con autenticación de Windows. Usa `-Docker` para probar el contenedor local con `MSSQL_SA_PASSWORD` configurada. Usa `-SoloSql` para comprobar los procedimientos sin iniciar la API. La verificación usa datos ficticios y elimina la base temporal al terminar.

Con SQL configurado, el ingreso de inventario recibe `uid`, `donacionUid`, `numero`, `componente`, `variante`, `versionPolitica`, `ubicacionUid` y `caducidad` de un donativo completo. La disponibilidad, solicitudes, cruces, reservas y entregas comparten la primaria. Para cruzar una unidad, primero vincula una muestra con el UID de la solicitud. El folio `SOL-` contiene su UID sin guiones. La entrega de este recorrido requiere cruce compatible, reserva para el folio y elegibilidad vigente de cada unidad. Usa las rutas de inventario para liberaciones y bloqueos con SQL.

Vuelve a ejecutar `007_Suministro.sql` si tu base de desarrollo ya tenía la primera versión de fase 4. El script conserva los cruces con una muestra identificable. La reserva y la entrega rechazan cruces cuya muestra fue rechazada o no se puede vincular al folio.

## Avisos y caducidad

Configura `Avisos__Clave` con el mismo secreto local de al menos 32 caracteres en la API y en el proyecto `TAHI_BancoSangre.Avisos`. Inicia la API en Development por el puerto 5080 o configura `Avisos__Api` con su URL local. Inicia el servicio de avisos con `dotnet run --project TAHI_BancoSangre.Avisos --urls http://127.0.0.1:5081`. Para un cliente web, configura `Avisos__Origen` con su origen exacto. Conecta a `/ws/inventario` y vuelve a consultar el inventario cuando llegue `inventario.actualizado`. El mensaje carece de datos de pacientes, donadores o unidades.

Programa `database/jobs/Expire-Inventory.ps1` con una cuenta del rol `BancoSangreExpirationJobRole` y el UID propio del proceso. Cada ejecución procesa hasta 100 vencimientos, registra la acción y cierra sus reservas activas. La disponibilidad y la entrega comprueban la fecha en la primaria aunque el proceso programado se atrase.

La réplica física, la autenticación entre servicios, la entrega anticipada de urgencias, Almacén, recepción y devoluciones siguen sujetos a la integración del equipo. El servicio de avisos y las rutas actuales se configuran para desarrollo local.

El laboratorio usa el catálogo activo y el procesamiento requiere una política vigente. La liberación depende de una revisión generada por el flujo clínico autorizado. El rol de la API puede leer revisiones, con permisos de escritura denegados. Los catálogos y las revisiones del ensayo son ficticios y existen únicamente en la base temporal.
