# Integración de servicios hospitalarios

La API publica las rutas de integración cuando `Integracion__Habilitada=true`. SEG emite los tokens de las cuentas de servicio. La API valida firma `RS256`, tipo `JWT`, emisor, audiencia y vigencia con 30 segundos de tolerancia. Comprueba el emisor de Discovery antes de obtener el JWKS y usa el gestor de metadatos para renovar las claves. [Referencia de autenticación de ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0)

## Configuración

| Variable | Uso |
| --- | --- |
| `ConnectionStrings__BancoSangre` | Cadena de la primaria con el rol de aplicación. Aplica las migraciones en orden según [la guía de base de datos](../database/README.md). |
| `Integracion__Habilitada` | Activa las rutas autenticadas. Por omisión están desactivadas. |
| `Seguridad__Url` | URL base de SEG. Se usa para descubrir los metadatos. |
| `Seguridad__MetadataAddress` | URL explícita de Discovery si difiere de la ruta predeterminada. |
| `Seguridad__Emisor` | Valor exacto de `iss`. Predeterminado `hospital-seguridad`. |
| `Seguridad__Audiencia` | Audiencia del token de acceso. Predeterminado `hospital-api`. |
| `Seguridad__PermitirHttpLaboratorio` | Activación explícita en `Development` para Discovery, JWKS y peticiones entrantes por HTTP en loopback. En ambientes compartidos se requiere HTTPS. |
| `Integracion__Servicios__urgencias__ClientId` | Cliente registrado en SEG. Debe coincidir con `client_id` y `sub`. |
| `Integracion__Servicios__urgencias__Modulo` | Nombre interno. Valores admitidos `urgencias`, `quirofano` y `piso-hospitalario`. |
| `Integracion__Servicios__urgencias__ModuloSeg` | Valor exacto del claim `modulo` firmado por SEG para ese cliente. |
| `Integracion__Servicios__urgencias__ActorUid` | UID estable de auditoría del servicio. |
| `Integracion__Servicios__urgencias__Permisos__0` | Primer permiso local aprobado. Agrega más con índices consecutivos. Una lista vacía deniega las operaciones. |

Cada entrada de servicio usa un cliente y UID propios. El nombre de la sección distingue las entradas de configuración. Usa los valores reportados por la instancia de SEG para cada cliente. Para pruebas locales con SQL y operador ficticio se puede activar `Integracion__PermitirDemoLocal=true` en Development. En producción las rutas de demostración están deshabilitadas.

Usa un token de acceso por servicio en `Authorization: Bearer …`. La API exige un `rol` de valor `SERVICIO` y valores inequívocos para `sub`, `client_id` y `modulo`. El registro local determina el módulo interno, el actor y los permisos. Los headers de demostración y los claims de `scope` no otorgan acceso en `/api/v1`. El límite es de 60 peticiones por minuto por servicio reconocido y por dirección para peticiones sin identidad reconocida.

## Swagger UI para pruebas

Configura `Documentacion__Habilitada=true` junto a `Integracion__Habilitada=true` y reinicia la API. Abre `/swagger` en la URL de Banco de Sangre. Swagger carga el [OpenAPI del repositorio](banco-sangre.openapi.yml) desde la misma API. Por omisión, la interfaz y el documento que sirve la API están deshabilitados.

Obtén un token de acceso de SEG mediante `client_credentials`. En **Authorize**, pega solo el token y elige **Try it out** en la operación que quieras probar con datos ficticios. Se aplican los mismos permisos y controles de acceso de `/api/v1`.

## Operaciones habilitadas

| Permiso | Operaciones bajo `/api/v1` |
| --- | --- |
| `banco-sangre.lectura` | Consultar disponibilidad, un folio propio y una entrega propia. |
| `banco-sangre.solicitudes` | Crear solicitudes y adicionales, modificar un folio propio y cancelar su saldo. La edición y cancelación requieren `020` y `021`. |
| `banco-sangre.recepciones` | Confirmar una entrega propia mediante `POST /entregas/{folioEntrega}/recepciones`. |
| `banco-sangre.destinos` | Reportar transfusión de una unidad de una entrega propia. |
| `banco-sangre.devoluciones` | Solicitar devolución de una unidad de una entrega propia. |
| `banco-sangre.hemovigilancia` | Reportar un posible evento adverso en `POST /reportes-eventos`. |

El cuerpo de recepción contiene `idOperacionOrigen` como UUID, `unidadesRecibidas` como arreglo de hasta 50 UUID sin duplicados y `observacion` cuando falte alguna unidad. El acuse registra todas las unidades de la entrega en una transacción. Las unidades omitidas quedan como faltantes. Un reenvío con el mismo UID, las mismas unidades en cualquier orden y la misma observación devuelve `200` con el UID original. La primera confirmación devuelve `201`.

Al reportar un evento adverso, envía un UUID de operación, la descripción y las referencias disponibles. Si se incluye un folio de entrega, la API verifica que pertenezca al módulo y concuerde con la solicitud, el paciente y la unidad que se indiquen. SQL Server guarda el actor, la fecha y el vínculo con la entrega. El seguimiento y el cierre requieren el flujo interno ya existente.

La prueba final del equipo requiere configurar el emisor, entregar un folio de prueba a cada módulo y verificar que solo su titular pueda consultarlo y confirmar su recepción. La prueba automatizada usa claves de prueba y verifica la autenticación sin solicitar credenciales reales. Consulta el [contrato hospitalario](banco-sangre.openapi.yml).

## Sesión del personal

Habilita `Seguridad__Personal__Habilitada=true` y configura `Seguridad__Url`, `Seguridad__Personal__ClientId`, `Seguridad__Personal__ClientSecret` en el almacén de secretos y `Seguridad__Personal__UrlPublica` con el origen de la interfaz. Para Angular local se puede usar `http://localhost:4200` con la excepción de laboratorio. En el entorno compartido usa el origen HTTPS.

Registra en SEG el cliente confidencial del módulo BS y las URIs exactas `/signin-oidc` y `/signout-callback-oidc` en ese mismo origen. Sirve Angular en el mismo origen público que la API y encamina ambas rutas de retorno al backend. El proxy Angular de desarrollo ya las encamina.

Si un proxy autorizado termina HTTPS, conserva el encabezado `Host` original y configura su IP en `Seguridad__ProxyConfiable`. La API usa `X-Forwarded-For` y `X-Forwarded-Proto` solo desde ese proxy. Para el inventario autenticado, Angular usa la capacidad `consulta-inventario` y consulta `/api/personal/inventario`. Cuando la API y el servicio Avisos comparten servidor, configura la misma clave con `Avisos__Clave` en ambos procesos y un origen público HTTPS exacto con `Avisos__Origen` en Avisos. Mantén el endpoint de revisión de inventario y el proceso Avisos en loopback. El proxy publica únicamente `/ws/inventario` con soporte de WebSocket. Angular recibe un aviso de cambio y vuelve a consultar inventario con la sesión y sus permisos.

El workflow de Angular genera el artefacto `tahi-bancosangre-angular` con el contenido de `frontend/dist/banco-sangre-web/browser/`. Publica esos archivos en la raíz del mismo origen HTTPS que la API. El servidor debe devolver `index.html` para las rutas de la SPA, como `/personal/solicitudes`, y encaminar `/api/*`, `/signin-oidc` y `/signout-callback-oidc` a .NET antes de aplicar esa regla. El archivo `proxy.conf.json` se usa con `ng serve` en desarrollo.

La bandeja del personal requiere `trazabilidad`. Para revisar un folio desde la bandeja, el operador necesita también `revision-clinica`. Angular toma estas capacidades y el token CSRF de la sesión. La API verifica ambos en cada escritura.

`GET /api/personal/inicio` inicia Authorization Code con PKCE S256. `GET /api/personal/sesion` requiere cookie y devuelve los roles de Banco de Sangre y un token CSRF. `POST /api/personal/salida` comprueba el token CSRF y elimina la sesión local antes de cerrar la sesión central. El cliente puede enviar el token por el campo `__RequestVerificationToken` o el encabezado `X-BS-CSRF`.

Los tokens quedan en el servidor. La sesión vence con el token de acceso. El almacenamiento de tickets actual es en memoria y es apropiado para una única instancia. Un despliegue con varias instancias requiere compartir los tickets y las claves de protección de datos.

### Matriz provisional de operaciones

Para probar las rutas bajo `/api/personal`, activa `Seguridad__Personal__OperacionesLaboratorio=true` junto con la sesión del personal en `Development` y usa SQL Server con datos ficticios. Las operaciones verifican la cookie y el rol. Para escrituras usa el token CSRF de `GET /api/personal/sesion` en el encabezado `X-BS-CSRF`. SQL recibe el UID autenticado de personal como actor. Las rutas de demostración quedan deshabilitadas con esta configuración predeterminada.

| Operación | BS_MEDICO | BS_PERSONAL_BANCO | BS_ADMIN |
| --- | --- | --- | --- |
| Consultar inventario, caducidad, equipo y temperatura | Sí | Sí | Sí |
| Consultar solicitudes pendientes y trazabilidad de unidades | Sí | Sí | |
| Registrar una revisión de solicitud o disponer una unidad asociada a una incidencia | Sí | | |
| Trasladar, conciliar o dar de baja unidades. Registrar lecturas, incidencias y confirmación del respaldo | | Sí | |
| Crear o cerrar reservas y registrar despachos | | Sí | |
| Consultar reportes agregados de demanda y consumo | | | Sí |
| Consultar existencias de Almacén | | Sí | Sí |
| Preparar una requisición de Almacén | | Sí | |
| Confirmar una requisición de Almacén | | | Sí |

Las capacidades de la sesión reflejan las operaciones disponibles para los roles de Banco de Sangre presentes. Almacén requiere habilitar su cliente para que sus rutas estén disponibles. Las combinaciones de roles acumulan permisos. La matriz hospitalaria requiere aprobación de los responsables del módulo.

Para el entorno compartido usa `Seguridad__Personal__OperacionesHabilitadas=true` y registra la matriz aprobada mediante entradas como `Seguridad__Personal__Permisos__reportes__0=BS_ADMIN`. Las operaciones sin asignación devuelven `403`. El arranque requiere una matriz con al menos un permiso autorizado y rechaza claves o roles desconocidos. Las demás claves son `consulta-inventario`, `trazabilidad`, `revision-clinica`, `operar-inventario`, `despacho`, `consultar-almacen`, `preparar-requisicion` `confirmar-requisicion`, `gestion-donadores`, `evaluar-donador`, `registrar-laboratorio`, `registrar-cruce`, `recibir-devoluciones` y `hemovigilancia`.

La matriz de laboratorio asigna gestión de donadores y registro de laboratorio a `BS_PERSONAL_BANCO`, evaluación y cruce a `BS_MEDICO`, y estadísticas a `BS_ADMIN`. En el entorno compartido cada capacidad requiere asignación explícita. Las escrituras usan la cuenta del personal autenticado como actor de SQL.

Aplica la migración `022_ProtocoloCruce.sql` antes de habilitar `Suministro__ProtocoloCruce` con la versión aprobada por el responsable clínico. En el entorno compartido las capacidades `registrar-cruce` y `despacho` requieren esta configuración. La reserva y el despacho ordinario comprueban la versión del último cruce y la vigencia de la unidad, y el vínculo y estado de la muestra. La liberación anticipada mantiene su configuración de demostración.

## Avance de Almacén

La migración `018_BorradoresAlmacen.sql` y el caso de uso de borradores permiten guardar y editar en SQL la petición prevista antes de confirmarla. El flujo preparado de confirmación congela esa petición antes del envío, conserva el acuse y evita que una respuesta tardía revierta un acuse ya registrado; un conflicto queda en revisión. El adaptador HTTP reutiliza los bytes guardados al reintentar. Estas piezas se prueban con servicios ficticios y no activan por sí mismas el envío real ni proporcionan permisos para el personal.

La consulta preparada toma como referencia el controlador publicado de Almacén en `develop`, `GET /api/inventario` con `unidad`, `almacen` y `clave`. Se debe confirmar que esa versión y los valores de configuración correspondan al entorno compartido. Una lista sin filas se informa como sin coincidencias, no como cero. La ruta externa, URL, identidad, permisos, área y claves habilitadas siguen pendientes de confirmación; no se debe utilizar esta implementación como integración hospitalaria operativa hasta acordarlos y probarlos.

La consulta externa y la confirmación se habilitan con SQL, `Almacen__Habilitado=true`, `Almacen__Url` con el origen HTTPS, `Almacen__Unidad`, `Almacen__Nombre` y `Almacen__AreaSolicitanteUid`. Para personal en un entorno compartido se requieren las políticas aprobadas y la autenticación de servicio de SEG. El servidor valida el área antes del envío.

Con `Almacen__Autenticacion=Seg`, configura `Seguridad__Url`, `Almacen__ClientId` y el secreto `Almacen__ClientSecret` a través del almacén de secretos del backend. El cliente pide el token en `/connect/token`, lo reutiliza hasta poco antes de `expires_in` y lo adjunta solo al origen HTTPS configurado de Almacén. Un reintento sigue usando el borrador y el cuerpo congelados. El modo `TokenFijo` conserva la configuración de laboratorio con `Almacen__Token`.

La prueba SQL temporal usa respuestas HTTP simuladas para verificar el reintento y la persistencia del acuse. La prueba conjunta requiere confirmar ruta, claves, áreas, permisos y credenciales con Almacén y verificar su acuse sobre un ambiente compartido. La exposición a usuarios requiere autenticación y autorización de personal.

## Demostración de urgencias y devoluciones

El equipo utiliza las reglas ficticias `DEMO-F5-1` para verificar el backend. Las rutas requieren `Development`, una conexión a SQL Server, las migraciones hasta `024` y `Demostracion__OperacionesClinicas=true`. Configura `Demostracion__MedicoUrgenciasUid` con un UUID ficticio distinto de `Persistencia__OperadorDemoUid`. La API solo acepta estas rutas por loopback. El contrato hospitalario `/api/v1` conserva sus reglas de despacho.

| Operación | Identidad de demostración | Datos y efecto |
| --- | --- | --- |
| `POST /api/demo/solicitudes/{folio}/liberaciones-anticipadas` | `medico-urgencias` | Registra `idOperacion`, `motivo` y de 1 a 50 UID distintos en `unidades` para un folio urgente de Urgencias. Queda pendiente de autorización. |
| `POST /api/demo/liberaciones-anticipadas/{uid}/autorizacion` | `banco-sangre` | Autoriza y registra el despacho en la misma transacción. Devuelve el `folioEntrega`, las unidades, la identidad del autorizante, las fechas y la versión de las reglas. |
| `GET /api/demo/liberaciones-anticipadas/{uid}` | `medico-urgencias` o `banco-sangre` | Consulta el estado de la autorización y el folio de entrega, cuando exista. |
| `POST /api/demo/devoluciones/{uid}/resolucion` | `banco-sangre` | Registra `idOperacion`, `disposicion`, `motivo` y `evidencia` de la evaluación ficticia. |

La identidad indicada en la tabla se envía en `X-Servicio-Simulado`. La liberación anticipada conserva el saldo y vuelve a comprobar las unidades al autorizar. Requiere unidades disponibles, vigentes, del componente solicitado, sin bloqueo ni reserva y cuyo cruce esté pendiente. Una vez despachadas, la entrega se consulta por las rutas habituales. Si el folio se cancela antes de la autorización, el seguimiento muestra `cancelada` y la operación de despacho se rechaza. Repetir una autorización exitosa devuelve el mismo folio. Reusar el UID inicial con datos distintos devuelve `409`.

La resolución requiere una devolución físicamente recibida en revisión. `REINCORPORAR` exige evidencia y que la unidad cumpla las condiciones existentes de elegibilidad del inventario. `RECHAZAR` mantiene la unidad fuera de disponibilidad. `BAJA` registra su retiro. El detalle interno conserva responsable, fecha, motivo y evidencia. El reintento idéntico devuelve la resolución guardada y los datos en conflicto devuelven `409`. La entrega previa y las cantidades de su solicitud se conservan.

El recorrido `database/checks/Verify-Fase4.ps1` verifica la restricción de actores, los reintentos, las tres disposiciones y el historial cuando una unidad reincorporada vuelve a entregarse. Se ejecuta sobre una base temporal con datos ficticios.

### Operaciones clínicas autenticadas

Aplica `023_OperacionesClinicas.sql`. Habilita `Suministro__ProtocoloUrgencias` y `Suministro__ProtocoloDevolucion` con las versiones aprobadas para el entorno. La matriz SEG debe asignar `solicitar-liberacion-urgente`, `autorizar-liberacion-urgente` y `resolver-devoluciones` a los responsables correspondientes. El solicitante y el autorizante de la misma liberación deben ser personas distintas. El cruce posterior se registra desde Suministro con el folio y el UID de unidad ya despachada.

Para registrar una revisión de liberación desde Procesamiento, aplica `024_RevisionLiberacion.sql` y configura `Suministro__ProtocoloRevisionLiberacion`, `Suministro__CodigoPruebaAbo` y `Suministro__CodigoPruebaRh`. Asigna `registrar-revision-liberacion` en la matriz SEG al personal autorizado a documentar la revisión clínica. La operación vincula la referencia aprobada, los resultados finales de la unidad y la vigencia. La liberación sigue siendo una operación posterior.

## Entregas que quedan para el equipo

| Responsable | Alcance y criterio de entrega |
| --- | --- |
| Integrante 2 | Conectar los clientes de Almacén con la API real para CU-39 y CU-42. Verificar credenciales del servicio, acuse, folio y reintentos con el equipo de Almacén. |
| Integrante 3 | Confirmar los protocolos y permisos SEG, y comprobar ambos flujos en el servidor compartido. |
