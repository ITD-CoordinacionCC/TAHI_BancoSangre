# Integración de servicios hospitalarios

La API publica las rutas de integración cuando `Integracion__Habilitada=true`. La autenticación valida la firma, el emisor, la audiencia, la vigencia y el tipo `at+jwt`. Requiere HTTPS para la solicitud y para los metadatos del emisor. El proveedor hospitalario emite los tokens de acceso de las cuentas de servicio. [Referencia de autenticación de ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0)

## Configuración

| Variable | Uso |
| --- | --- |
| `ConnectionStrings__BancoSangre` | Cadena de la primaria con el rol de aplicación. Aplica las migraciones hasta 017. |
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
| `banco-sangre.solicitudes` | Crear solicitudes y adicionales sobre un folio propio. |
| `banco-sangre.recepciones` | Confirmar una entrega propia mediante `POST /entregas/{folioEntrega}/recepciones`. |
| `banco-sangre.destinos` | Reportar transfusión de una unidad de una entrega propia. |
| `banco-sangre.devoluciones` | Solicitar devolución de una unidad de una entrega propia. |
| `banco-sangre.hemovigilancia` | Reportar un posible evento adverso en `POST /reportes-eventos`. |

El cuerpo de recepción contiene `idOperacionOrigen` como UUID, `unidadesRecibidas` como arreglo de hasta 50 UUID sin duplicados y `observacion` cuando falte alguna unidad. El acuse registra todas las unidades de la entrega en una transacción. Las unidades omitidas quedan como faltantes. Un reenvío con el mismo UID, las mismas unidades en cualquier orden y la misma observación devuelve `200` con el UID original. La primera confirmación devuelve `201`.

Al reportar un evento adverso, envía un UUID de operación, la descripción y las referencias disponibles. Si se incluye un folio de entrega, la API verifica que pertenezca al módulo y concuerde con la solicitud, el paciente y la unidad que se indiquen. SQL Server guarda el actor, la fecha y el vínculo con la entrega. El seguimiento y el cierre requieren el flujo interno ya existente.

La prueba final del equipo requiere configurar el emisor, entregar un folio de prueba a cada módulo y verificar que solo su titular pueda consultarlo y confirmar su recepción. La prueba automatizada usa claves de prueba y verifica la autenticación sin solicitar credenciales reales. Consulta el [contrato hospitalario](banco-sangre.openapi.yml).

## Entregas que quedan para el equipo

| Responsable | Alcance y criterio de entrega |
| --- | --- |
| Integrante 2 | Conectar los clientes de Almacén con la API real para CU-39 y CU-42. Verificar credenciales del servicio, acuse, folio y reintentos con el equipo de Almacén. |
| Integrante 3 | Completar la entrega anticipada de urgencia y la resolución de devoluciones. Confirmar las reglas con el responsable clínico y demostrar autorización, trazabilidad y bloqueo de unidades hasta su disposición. |
