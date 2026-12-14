# Contratos iniciales de Banco de Sangre

Base de integración pendiente de confirmación con los equipos responsables. Los archivos [Banco de Sangre](banco-sangre.openapi.yml) y [Almacén](almacen.openapi.yml) contienen rutas, campos, respuestas HTTP y ejemplos ficticios. La API incluye `GET /api/estado` y seis operaciones de demostración en `/api/demo`, documentadas en [recorridos de demostración](inventario-demo.openapi.yml). Las rutas `/api/v1` de estos contratos se mantienen como propuesta de integración.

## Identificación

- El UID es estable y distinto para donador, donación, unidad, solicitud y entrega. UUID es la propuesta de formato. El donador existente conserva su UID en el CU-02.
- El servicio emisor proporciona su UID de solicitud. Banco de Sangre devuelve su folio y registra su procedencia. La identidad del módulo emisor proviene de la autenticación acordada.
- Repetir una creación con el mismo módulo, UID de origen y datos devuelve su folio original. El mismo UID con datos distintos genera un conflicto y conserva el original.

## Servicios hospitalarios

| Operación | Intercambio propuesto |
|---|---|
| CU-20 · `GET /api/v1/disponibilidad` | El servicio indica el componente y recibe el conteo y la hora de consulta. Si la lectura vigente falla, recibe `503`. |
| CU-21 y CU-41 · `POST /api/v1/solicitudes` | El servicio envía UID de origen, UID del paciente, componente, cantidad y prioridad. Urgencias incluye el UID de Triage cuando corresponda. Banco de Sangre devuelve folio y estado inicial. La misma ruta admite una urgencia sin folio previo. |
| CU-22 · `GET /api/v1/solicitudes/{folio}` | El servicio autorizado consulta estado, cantidades solicitadas, reservadas, entregadas, canceladas y pendientes de entrega. Las reservadas son parte de las pendientes de entrega. |
| CU-41 · `POST /api/v1/solicitudes/{folio}/adicionales` | El servicio envía un UID de origen propio y lo solicitado. Banco de Sangre hereda el UID del paciente del folio original, devuelve el folio del adicional y conserva las entregas anteriores. |
| CU-27 · `GET /api/v1/entregas/{folioEntrega}` | El servicio autorizado obtiene las referencias de las unidades despachadas. |
| CU-28 a CU-30 · Recepciones, destinos y devoluciones | El servicio receptor envía su UUID de operación y las referencias a la entrega o unidad que correspondan. Banco de Sangre devuelve un identificador del registro. |
| CU-32 · `POST /api/v1/reportes-eventos` | El servicio receptor envía el UUID de operación, la descripción y las UID de paciente, folio y unidades disponibles. Banco de Sangre devuelve un acuse para seguimiento. |

Urgencias, Quirófano y Piso Hospitalario comparten el contrato básico. Queda por confirmar el UID del paciente, el UID de Triage, la prioridad, las entregas parciales, las excepciones autorizadas y el responsable de confirmar recepción y destino. Expediente y las reservas automáticas de cirugía siguen como propuestas.

## Almacén

Banco de Sangre inicia la consulta del CU-39 con el identificador del insumo. Almacén proporciona existencias, unidad de medida y fecha de actualización cuando estén disponibles. Un fallo de comunicación se distingue de una existencia confirmada de cero. Requisiciones y reporte de insumos usados requieren acuerdo.

La propuesta inicial de `GET /api/v1/insumos/{insumoId}/disponibilidad` aún requiere confirmación. El código publicado de Almacén en `develop` (referencia `25931fa5`) implementa `GET /api/inventario?unidad=...&almacen=...&clave=...`, con permiso `almacen.inventario.leer`. Devuelve una lista de saldos por ubicación y lote y un campo `libre` por fila. La versión desplegada y los valores de `unidad` y `almacen` deben acordarse con ese equipo antes de activar la integración.

El adaptador preparado suma `libre` cuando las filas corresponden a la clave. Una respuesta con filas y suma cero se distingue de un fallo. Una lista vacía se informa como **sin coincidencias**, sin afirmar que el catálogo tenga el insumo ni que su saldo sea cero. La respuesta observada no confirma la unidad de medida. Las consultas fallidas o respuestas inválidas no se convierten en cero. La integración sigue deshabilitada hasta acordar conexión y seguridad.

## Respuestas y reintentos

Las creaciones nuevas devuelven `201`. Si se pierde la respuesta, el emisor reenvía el mismo UID de origen y contenido y obtiene el mismo folio o acuse con `200`. Si el UID coincide y cambia el contenido, la operación devuelve `409`. La idempotencia de solicitudes se comparte entre la ruta inicial y la complementaria. El folio original forma parte de la identidad del contenido del adicional. Para confirmaciones, destinos, devoluciones y reportes se propone acotar el UID por módulo y tipo de operación, y comprobar también el recurso destinatario.

Las credenciales y permisos se validan del lado de la API. Un servicio no puede consultar un folio de otro por conocer su valor. El emisor de los tokens, sus permisos y los catálogos de componente, prioridad y destino requieren acuerdo entre equipos. Los códigos de los ejemplos permiten preparar simulaciones.

## Estados que deben distinguirse

Una unidad almacenada puede estar pendiente de liberación. Para aparecer como lista para urgencias debe estar liberada, vigente y sin bloqueo ni reserva activa. Consultar disponibilidad deja el estado intacto. La reserva pertenece a un folio y la entrega registra la salida física. Recepción, devolución y destino conservan su propio historial.

La API vuelve a validar el estado al asignar y entregar. La propuesta es leer la primaria para el conteo urgente y usar la réplica para reportes que toleren retraso. Si una unidad queda bloqueada por una falla de conservación tras reservarse, debe impedirse su entrega y mantenerse visible el saldo pendiente.

## Criterios de integración

- Una urgencia complementaria conserva el folio original como referencia y las entregas previas.
- Dos solicitudes concurrentes solo pueden obtener una reserva activa para la misma unidad.
- Un reintento de la entrega registra una sola salida por unidad para la misma operación.
- El servicio WebSocket recibe avisos confirmados desde la API. Tras un aviso o una reconexión, la interfaz consulta el estado según sus permisos.
- Las reglas de cruce, liberación y contingencia requieren validación del protocolo del hospital antes de programarse.

## Aprobaciones pendientes

| Equipo | Decisión que debe confirmar |
|---|---|
| Urgencias | Referencia del paciente y del Triage, origen de la prioridad y datos mínimos en una urgencia. |
| Quirófano | Folio que enviará en pedidos adicionales, prioridad y manejo de la entrega parcial. |
| Piso Hospitalario y demás servicios receptores | Quién confirma recepción, informa destino, inicia devoluciones y envía reportes. Definir los datos mínimos de cada operación. |
| Almacén | Ruta real, catálogo de insumos, unidad de medida y significado del saldo disponible. |
| Equipo de integración | Identidad de los servicios, permisos, catálogos compartidos y criterio de aceptación del contrato. |
