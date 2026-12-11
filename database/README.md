# SQL Server de Banco de Sangre

## Preparar la base de desarrollo

Los scripts se aplican en orden numérico. Ejecuta `001_Create_BancoSangreDb.sql` al crear una base de desarrollo. Para una base que ya tiene el esquema inicial, aplica las migraciones pendientes hasta `021`. Si ya aplicaste hasta `019`, aplica `020_ControlOperativo.sql` y `021_RefrigeracionYSolicitudes.sql`. Con `sqlcmd`, usa `-b` para detener el proceso al primer error.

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

Las operaciones siguientes requieren las migraciones `020` y `021`. En desarrollo se usan desde `/api/demo` con el actor simulado `banco-sangre`, salvo la edición y cancelación, que usan el módulo dueño del folio. Las rutas `/api/v1` de edición y cancelación usan el permiso `banco-sangre.solicitudes`.

| Caso | Operación |
| --- | --- |
| CU-12 | `POST /inventario/unidades/{uid}/traslados` con `origenUid`, `destinoUid`, `operacionUid` y `motivo`. El destino debe acreditar conservación vigente. |
| CU-13 | `POST /refrigeracion/equipos/{uid}/lecturas` con `eventoUid`, `medidaUtc`, `celsius` y `origen`; `GET /refrigeracion/equipos/{uid}/temperatura` consulta la última lectura. La vigencia inicial es de 15 minutos y puede configurarse por equipo. Los límites salen de las políticas vigentes de las unidades en esa ubicación. |
| CU-14 | `POST /inventario/incidencias-conservacion/{uid}/unidades/{unidad}/resolucion` con `operacionUid`, `disposicion` y `evidencia`. Admite `MANTENER_BLOQUEO`, `LEVANTAR_BLOQUEO` y `BAJA`. |
| CU-16 | `GET /inventario/alertas-caducidad?horas=24` separa unidades vencidas y próximas a vencer. |
| CU-17 | `POST /inventario/unidades/{uid}/baja` con `operacionUid`, `motivo` y `destino`. Una reserva vigente devuelve conflicto con su folio. |
| CU-18 | `POST /inventario/ubicaciones/{uid}/conciliaciones` con `operacionUid`, `unidadesObservadas` y `motivo`. Registra faltantes y sobrantes. Los movimientos y bajas derivados se autorizan y registran por sus propias operaciones. |
| CU-19 | `GET /inventario/unidades/{uid}/trazabilidad` devuelve el vínculo con la donación, los movimientos y los destinos registrados por entrega. |
| CU-23 | `PATCH /solicitudes/{folio}` modifica cantidad y prioridad. `POST /solicitudes/{folio}/cancelacion` cancela el saldo. En integración ambos usan `idOperacionOrigen`; en demo la edición usa `operacionUid` y la cancelación conserva `uidCancelacionOrigen`. |
| CU-24 | `POST /solicitudes/{folio}/revision` con `operacionUid`, `decision`, `prioridad`, `motivo` y `triageUid` opcional. Admite `ACEPTAR`, `PEDIR_CORRECCION` y `RECHAZAR`. |
| CU-35 | `GET /refrigeracion/equipos/{uid}` consulta estado operativo, respaldo y mantenimientos registrados. |
| CU-36 | `POST /inventario/incidencias-conservacion/{uid}/confirmacion-respaldo` con `operacionUid`, `resultado`, `equipoRecuperado` y `evidencia`. El operador verifica el equipo en sitio y registra el resultado; las unidades conservan su evaluación pendiente. |
| CU-39 y CU-42 | Con la integración saliente habilitada, `GET /almacen/insumos/{clave}` consulta existencias y `POST /almacen/borradores/{uid}/confirmacion` confirma la requisición y obtiene el acuse. Consulta las variables en la [guía de integración](../docs/integracion-fase5.md). |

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
| CU-14 parcial | `POST /api/demo/inventario/incidencias-conservacion` con `uid`, `equipoUid`, `tipo`, `descripcion` y `unidades` (UIDs identificados manualmente). Registra el incidente y bloquea esas unidades de la ubicación del equipo. Repetir el UID con los mismos datos no duplica el registro. No determina automáticamente qué unidades estuvieron expuestas, ni permite resolver o liberar bloqueos. |
| Seguimiento de incidencia | `GET /api/demo/inventario/incidencias-conservacion/{uid}` devuelve equipo, descripción, responsable, unidades afectadas, su evaluación y bloqueos activos, y las observaciones de contingencia registradas. Exclusivo del operador simulado. |
| CU-36 parcial | `POST /api/demo/inventario/incidencias-conservacion/{uid}/contingencia` registra la observación manual de un corte eléctrico mediante `operacionUid`, `estadoRespaldo` (`ACTIVE`, `FAILED` o `UNKNOWN`), `equipoRecuperado` y `notas`. Guarda responsable y fecha; reintentar con los mismos datos no duplica. No activa equipos ni libera unidades; requiere `013`. |
| CU-38 | `GET /api/demo/inventario/demanda?desde=...&hasta=...` cuenta por componente las solicitudes recibidas en el periodo (inicio incluido y fin excluido), sus unidades entregadas y su saldo actual. Las solicitudes canceladas o rechazadas conservan el total solicitado, pero no suman saldo pendiente. No es un informe histórico a fecha de corte. |
| CU-42 parcial | `PUT /api/demo/almacen/borradores/{uid}` guarda o edita una requisición en borrador con `areaSolicitanteId`, `prioridad` opcional y `partidas` con `clave`, `cantidad` y `unidadBase`. Guarda la petición prevista y su hash; no confirma, envía ni comprueba que el área o las claves estén habilitadas en Almacén. Requiere `018`. |
| CU-32 | `POST /api/demo/hemovigilancia/reportes` con `origenUid`, `tipo`, `descripcion` y las referencias disponibles en `solicitudUid`, `pacienteUid` y `unidades`. Valida las unidades contra las entregas del módulo. |
| CU-33 | `POST /api/demo/hemovigilancia/reportes/{uid}/seguimientos` con `hallazgos`, `acciones`, `pendiente` y `unidades` opcionales. Conserva el historial. |
| CU-34 | `POST /api/demo/hemovigilancia/reportes/{uid}/cierre` con `resolucion`. Requiere seguimiento resuelto. |
| CU-37 | `GET /api/demo/donadores/estadisticas?desde=2026-12-01T00:00:00Z&hasta=2027-01-01T00:00:00Z`. Cuenta donadores únicos con registro, evaluación o extracción en el periodo y devuelve conteos separados de evaluaciones y extracciones. El inicio se incluye y el fin se excluye. |
| Cancelación | `POST /api/demo/solicitudes/{folio}/cancelacion` con `uidCancelacionOrigen` y `motivo`, usando el módulo simulado propietario del folio. Cancela el saldo, conserva entregas previas y libera reservas; repetir el UID con los mismos datos devuelve el mismo resultado. Requiere la migración `010`. |
| CU-30 | `POST /api/demo/entregas/{folioEntrega}/unidades/{unidadUid}/devoluciones` con `idOperacionOrigen` (UUID) y `motivo`. Comprueba el módulo, la entrega y la unidad; el reintento idéntico conserva el acuse. Requiere la migración `011`. |
| CU-28 | `POST /api/demo/entregas/{folioEntrega}/unidades/{unidadUid}/recepcion` con `idOperacionOrigen`, `resultado` y `notas` obligatorias si hay diferencia. Solo el módulo propietario registra la recepción. El acuse usa un UID estable y la fecha la registra SQL Server. La entrega queda recibida al confirmar todas las unidades con `RECEIVED`. Las unidades faltantes, dañadas o con otra diferencia dejan la entrega en recepción parcial. Requiere `014`. |
| CU-31 parcial | `POST /api/demo/devoluciones/{uid}/recepcion` con `idOperacion` (UUID) y `condicion`, usando el operador simulado. Registra fecha y responsable y deja la unidad en revisión y fuera de disponibilidad. El operador puede consultar la trazabilidad en `GET /api/demo/devoluciones/{uid}`. La resolución y la liberación posterior dependen del protocolo clínico. |
| CU-29 | `POST /api/demo/entregas/{folioEntrega}/unidades/{unidadUid}/destinos` con `idOperacionOrigen` (UUID), `destino: TRANSFUNDIDA` e `informadoEn` en UTC. La migración `015` exige que la fecha de un registro nuevo esté entre el despacho y la hora actual de la primaria. Una repetición idéntica conserva el acuse anterior. |
| CU-40 | `GET /api/demo/consumo?desde=...&hasta=...`, con fechas UTC y operador simulado. Por módulo, cuenta unidades entregadas, devueltas físicamente y reportadas como transfundidas; cada cuenta usa la fecha de su propio evento. El inicio se incluye y el fin se excluye. |
| Entregas de una solicitud | `GET /api/demo/solicitudes/{folio}` incluye `entregas` con los mismos folios y unidades que devuelve la consulta de cada entrega. La subruta `/entregas` devuelve solo la lista. Ambas requieren el módulo propietario. El formato del comprobante para integración sigue pendiente de confirmación. |

## Verificación e integración

El workflow del equipo ejecuta la suite de .NET y un job de integración con SQL Server en Docker. Desde la raíz, compila en Release y ejecuta `./database/checks/Verify-Fase4.ps1` para usar SQL Server nativo con autenticación de Windows. Usa `-Docker` para probar el contenedor local con `MSSQL_SA_PASSWORD` configurada. Usa `-SoloSql` para comprobar los procedimientos sin iniciar la API. La verificación usa datos ficticios y elimina la base temporal al terminar. El recorrido completo inicia también el servicio de avisos, rechaza un origen no autorizado y comprueba que una modificación confirmada produzca un aviso sin datos clínicos.

Con SQL configurado, el ingreso de inventario recibe `uid`, `donacionUid`, `numero`, `componente`, `variante`, `versionPolitica`, `ubicacionUid` y `caducidad` de un donativo completo. La disponibilidad, solicitudes, cruces, reservas y entregas comparten la primaria. Para cruzar una unidad, primero vincula una muestra con el UID de la solicitud. El folio `SOL-` contiene su UID sin guiones. La entrega de este recorrido requiere cruce compatible, reserva para el folio y elegibilidad vigente de cada unidad. Usa las rutas de inventario para liberaciones y bloqueos con SQL.

Vuelve a ejecutar `007_Suministro.sql` si tu base de desarrollo ya tenía la primera versión de fase 4. El script conserva los cruces con una muestra identificable. La reserva y la entrega rechazan cruces cuya muestra fue rechazada o no se puede vincular al folio.

## Avisos y caducidad

Configura `Avisos__Clave` con el mismo secreto local de al menos 32 caracteres en la API y en el proyecto `TAHI_BancoSangre.Avisos`. Inicia la API en Development por el puerto 5080 o configura `Avisos__Api` con su URL local. Inicia el servicio de avisos con `dotnet run --project TAHI_BancoSangre.Avisos --urls http://127.0.0.1:5081`. Para un cliente web, configura `Avisos__Origen` con su origen exacto. Conecta a `/ws/inventario` y vuelve a consultar el inventario cuando llegue `inventario.actualizado`. El mensaje carece de datos de pacientes, donadores o unidades.

Para probar el cliente Angular local, configura `Avisos__Origen` como `http://localhost:4200`, inicia la interfaz con `npm start` desde `frontend` y abre esa misma dirección. Selecciona **Consultar inventario**. El servidor de desarrollo redirige la consulta a la API y los avisos al puerto 5081; si usas otro origen, configúralo exactamente en el servicio de avisos. La clave permanece en los servicios, no se envía al navegador. Este cliente es una demostración local, no un mecanismo de autenticación para producción.

Programa `database/jobs/Expire-Inventory.ps1` con una cuenta del rol `BancoSangreExpirationJobRole` y el UID propio del proceso. Cada ejecución procesa hasta 100 vencimientos, registra la acción y cierra sus reservas activas. La disponibilidad y la entrega comprueban la fecha en la primaria aunque el proceso programado se atrase.

Para Docker se incluye el perfil `caducidad`: ejecuta el procedimiento al iniciar y después cada 300 segundos, con la cuenta y el UID configurados en el archivo local de entorno. Procesa lotes de hasta 100 unidades, reintenta si SQL no responde y conserva un registro limitado. La cuenta debe pertenecer al rol `BancoSangreExpirationJobRole`; no se debe usar `sa` para este proceso. El perfil requiere crear esa cuenta previamente.

El perfil `replica` inicia una segunda instancia SQL Server local en el puerto 14334. Las dos instancias necesitan un grupo de disponibilidad de lectura, certificados, respaldo y una cuenta de lectura configurados por separado; iniciar el contenedor por sí solo no configura la replicación. La primaria atiende escrituras y decisiones de disponibilidad. Las estadísticas de donadores pueden usar `ConnectionStrings__BancoSangreLectura`, con datos posiblemente retrasados; si se configura y falla, la consulta informa el fallo. Este grupo de lectura sin clúster no proporciona conmutación automática ante fallos.

Para levantar los dos contenedores en otro equipo, configura contraseñas distintas para la primaria y la secundaria en un archivo local basado en `.env.example` y ejecuta desde `database`:

```powershell
docker compose --env-file "$env:LOCALAPPDATA\BancoSangre\dev.env" --profile replica up -d --wait sqlserver replica
```

El comando anterior solo inicia los contenedores. Después de crear y migrar `BancoSangreDb` como se indicó arriba, ejecuta el instalador desde la raíz del repositorio con Python 3.9 o posterior:

```powershell
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\BancoSangre" | Out-Null
python database/Configure-ReadReplica.py --secretos "$env:LOCALAPPDATA\BancoSangre\replica-secrets.json"
```

El instalador es para **instancias locales nuevas** con los nombres y puertos del Compose. Verifica que no exista ya una configuración HADR, certificado maestro o cuenta de lectura, y que la base no exista en la secundaria. Hace un respaldo de la primaria, crea certificados y la cuenta limitada, configura un grupo sin clúster y espera la sincronización. Si algo falla, conserva el respaldo y el estado parcial para revisión; no elimina bases ni intenta reparar configuraciones existentes. El archivo de secretos debe ser nuevo y estar fuera del repositorio; protégelo y nunca lo compartas. La guía de referencia es la [documentación oficial de grupos de disponibilidad de lectura](https://learn.microsoft.com/en-us/sql/linux/sql-server-linux-availability-group-configure-rs).

Para que la API use la cuenta limitada, en la terminal donde se vaya a iniciar establece la conexión de lectura sin imprimir la contraseña:

```powershell
$credenciales = Get-Content "$env:LOCALAPPDATA\BancoSangre\replica-secrets.json" -Raw | ConvertFrom-Json
$env:ConnectionStrings__BancoSangreLectura = "Server=127.0.0.1,14334;Database=BancoSangreDb;User ID=$($credenciales.read_user);Password=$($credenciales.read_password);Encrypt=True;TrustServerCertificate=True;ApplicationIntent=ReadOnly"
```

También se requiere la conexión y el operador de la primaria descritos arriba. La instalación se verificó con dos contenedores y una base ficticia: se comprobó que un cambio llegó a la secundaria y que la cuenta de consulta no puede actualizar datos. El grupo es asíncrono y no ofrece conmutación automática. No ejecutes el instalador sobre una réplica ya configurada ni uses esta configuración de desarrollo para producción.

La autenticación entre servicios y la recepción por entrega están implementadas en las rutas de [integración hospitalaria](../docs/integracion-fase5.md). Queda pendiente configurar y verificar el emisor real con cada módulo. La fase 5 incluye la [demostración de urgencias y devoluciones](../docs/integracion-fase5.md#demostración-de-urgencias-y-devoluciones) con la migración `019`. Quedan pendientes la conexión real con Almacén y la validación clínica para un entorno hospitalario. La corrección de discrepancias de recepción requiere un procedimiento acordado con el hospital. El servicio de avisos y las rutas de demostración se configuran para desarrollo local.

El laboratorio usa el catálogo activo y el procesamiento requiere una política vigente. La liberación depende de una revisión generada por el flujo clínico autorizado. El rol de la API puede leer revisiones, con permisos de escritura denegados. Los catálogos y las revisiones del ensayo son ficticios y existen únicamente en la base temporal.
