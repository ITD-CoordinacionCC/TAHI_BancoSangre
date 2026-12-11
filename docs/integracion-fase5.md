# Integración de servicios hospitalarios

La API publica las rutas de integración cuando `Integracion__Habilitada=true`. La autenticación valida la firma, el emisor, la audiencia, la vigencia y el tipo `at+jwt`. Requiere HTTPS para la solicitud y para los metadatos del emisor. El proveedor hospitalario emite los tokens de acceso de las cuentas de servicio. [Referencia de autenticación de ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0)

## Configuración

| Variable | Uso |
| --- | --- |
| `ConnectionStrings__BancoSangre` | Cadena de la primaria con el rol de aplicación. Aplica las migraciones en orden según [la guía de base de datos](../database/README.md). |
| `Integracion__Habilitada` | Activa las rutas autenticadas. Por omisión están desactivadas. |
| `Integracion__Autoridad` | URL HTTPS para descubrir metadatos OpenID Connect y claves de firma. |
| `Integracion__Emisor` | Valor exacto del claim `iss`. |
| `Integracion__Audiencia` | Identificador de esta API en el emisor. |
| `Integracion__Servicios__urgencias__Sujeto` | Valor exacto de `sub` del servicio de Urgencias. |
| `Integracion__Servicios__urgencias__ActorUid` | UID de auditoría asignado al servicio de Urgencias. |

Registra Quirófano y Piso Hospitalario con `quirofano` y `piso-hospitalario` en lugar de `urgencias`. Cada entrada debe tener sujeto y UID propios. Para pruebas locales con SQL y operador ficticio se puede activar `Integracion__PermitirDemoLocal=true` en Development. En producción las rutas de demostración están deshabilitadas.

Usa un token de acceso por servicio en `Authorization: Bearer …`. La API identifica el módulo por `sub` y los permisos por el claim de texto `scope`, separado por espacios. Los headers de demostración se ignoran en `/api/v1`. El límite es de 60 peticiones por minuto por servicio reconocido y por dirección para peticiones sin identidad autorizada.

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

## Avance de Almacén

La migración `018_BorradoresAlmacen.sql` y el caso de uso de borradores permiten guardar y editar en SQL la petición prevista antes de confirmarla. El flujo preparado de confirmación congela esa petición antes del envío, conserva el acuse y evita que una respuesta tardía revierta un acuse ya registrado; un conflicto queda en revisión. El adaptador HTTP reutiliza los bytes guardados al reintentar. Estas piezas se prueban con servicios ficticios y no activan por sí mismas el envío real ni proporcionan permisos para el personal.

La consulta preparada toma como referencia el controlador publicado de Almacén en `develop`, `GET /api/inventario` con `unidad`, `almacen` y `clave`. Se debe confirmar que esa versión y los valores de configuración correspondan al entorno compartido. Una lista sin filas se informa como sin coincidencias, no como cero. La ruta externa, URL, identidad, permisos, área y claves habilitadas siguen pendientes de confirmación; no se debe utilizar esta implementación como integración hospitalaria operativa hasta acordarlos y probarlos.

El borrador está disponible con SQL en desarrollo. La consulta externa y la confirmación se habilitan solo en la API de desarrollo local con `Almacen__Habilitado=true`, `Almacen__Url` con el origen HTTPS, `Almacen__Unidad`, `Almacen__Nombre` para el almacén, `Almacen__AreaSolicitanteUid` y `Almacen__Token` con el token de servicio vigente. El servidor valida el área antes del envío. Guarda el token como secreto local y renuévalo según el proveedor de Almacén.

La prueba SQL temporal usa respuestas HTTP simuladas para verificar el reintento y la persistencia del acuse. La prueba conjunta requiere confirmar ruta, claves, áreas, permisos y credenciales con Almacén y verificar su acuse sobre un ambiente compartido. La exposición a usuarios requiere autenticación y autorización de personal.

## Demostración de urgencias y devoluciones

El equipo utiliza las reglas ficticias `DEMO-F5-1` para verificar el backend. Las rutas requieren `Development`, una conexión a SQL Server, la migración `019` y `Demostracion__OperacionesClinicas=true`. Configura `Demostracion__MedicoUrgenciasUid` con un UUID ficticio distinto de `Persistencia__OperadorDemoUid`. La API solo acepta estas rutas por loopback. El contrato hospitalario `/api/v1` conserva sus reglas de despacho.

| Operación | Identidad de demostración | Datos y efecto |
| --- | --- | --- |
| `POST /api/demo/solicitudes/{folio}/liberaciones-anticipadas` | `medico-urgencias` | Registra `idOperacion`, `motivo` y de 1 a 50 UID distintos en `unidades` para un folio urgente de Urgencias. Queda pendiente de autorización. |
| `POST /api/demo/liberaciones-anticipadas/{uid}/autorizacion` | `banco-sangre` | Autoriza y registra el despacho en la misma transacción. Devuelve el `folioEntrega`, las unidades, la identidad del autorizante, las fechas y la versión de las reglas. |
| `GET /api/demo/liberaciones-anticipadas/{uid}` | `medico-urgencias` o `banco-sangre` | Consulta el estado de la autorización y el folio de entrega, cuando exista. |
| `POST /api/demo/devoluciones/{uid}/resolucion` | `banco-sangre` | Registra `idOperacion`, `disposicion`, `motivo` y `evidencia` de la evaluación ficticia. |

La identidad indicada en la tabla se envía en `X-Servicio-Simulado`. La liberación anticipada conserva el saldo y vuelve a comprobar las unidades al autorizar. Requiere unidades disponibles, vigentes, del componente solicitado, sin bloqueo ni reserva y cuyo cruce esté pendiente. Una vez despachadas, la entrega se consulta por las rutas habituales. Si el folio se cancela antes de la autorización, el seguimiento muestra `cancelada` y la operación de despacho se rechaza. Repetir una autorización exitosa devuelve el mismo folio. Reusar el UID inicial con datos distintos devuelve `409`.

La resolución requiere una devolución físicamente recibida en revisión. `REINCORPORAR` exige evidencia y que la unidad cumpla las condiciones existentes de elegibilidad del inventario. `RECHAZAR` mantiene la unidad fuera de disponibilidad. `BAJA` registra su retiro. El detalle interno conserva responsable, fecha, motivo y evidencia. El reintento idéntico devuelve la resolución guardada y los datos en conflicto devuelven `409`. La entrega previa y las cantidades de su solicitud se conservan.

El recorrido `database/checks/Verify-Fase4.ps1` verifica la restricción de actores, los reintentos, las tres disposiciones y el historial cuando una unidad reincorporada vuelve a entregarse. Se ejecuta sobre una base temporal con datos ficticios.

## Entregas que quedan para el equipo

| Responsable | Alcance y criterio de entrega |
| --- | --- |
| Integrante 2 | Conectar los clientes de Almacén con la API real para CU-39 y CU-42. Verificar credenciales del servicio, acuse, folio y reintentos con el equipo de Almacén. |
| Integrante 3 | Entrega anticipada y resolución de devoluciones verificables en desarrollo. El uso hospitalario requeriría revisión clínica y un protocolo aprobado. |
