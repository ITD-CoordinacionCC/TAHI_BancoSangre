# Arquitectura interna de Banco de Sangre

La base de implementación será **arquitectura hexagonal con CQRS**. Se mantiene una API de Banco de Sangre organizada por área funcional. Angular sin SSR, la API, el servicio WebSocket y los jobs se ejecutarán por separado según el despliegue acordado. Inventario y Suministro comparten las operaciones transaccionales de Banco de Sangre.

## Responsabilidades y dependencias

La solución separa las dependencias en cuatro proyectos. Las referencias apuntan hacia el centro del dominio.

| Proyecto | Responsabilidad | Referencias |
|---|---|---|
| TAHI_BancoSangre.Dominio | Entidades, conceptos y reglas propias del banco de sangre. | Ninguna capa externa. |
| TAHI_BancoSangre.Aplicacion | Casos de uso, consultas CQRS, validación de entrada y puertos. | Dominio y MediatR. |
| TAHI_BancoSangre.Infraestructura | Adaptadores para persistencia, Almacén y avisos. Actualmente contiene adaptadores de demostración en memoria. | Aplicación y Dominio. |
| TAHI_BancoSangre | API HTTP y composición de dependencias. | Aplicación, Dominio e Infraestructura. |
| TAHI_BancoSangre.Tests | Pruebas unitarias y de integración de los casos expuestos. | API, Aplicación, Dominio e Infraestructura. |

La API traduce HTTP a solicitudes CQRS y usa MediatR para despachar los casos. Aplicación define interfaces para sus dependencias externas. Infraestructura implementa esos puertos. Program.cs compone los adaptadores al iniciar el servicio. Las consultas CQRS se despachan mediante MediatR, conforme al requisito del profesor.
## Lecturas, escrituras y tiempo real

- Las consultas con tolerancia al retraso, como los indicadores históricos, pueden leer la réplica. La disponibilidad inmediata de CU-20 y CU-41 consulta la primaria. Si esa consulta falla, la API devuelve indisponibilidad y deja visible que falta confirmar el conteo.
- La primaria es responsable de las escrituras. La asignación verifica elegibilidad, estado y caducidad en la misma operación que compromete la unidad. Una garantía transaccional impedirá dos reservas activas de una misma unidad. La entrega vuelve a verificar las condiciones y registra la salida una sola vez para la misma operación.
- Los jobs ejecutan tareas internas, como revisar alertas de conservación, a través de casos de uso autorizados. La API confirma cambios antes de enviar avisos al WebSocket separado. El aviso lleva la referencia mínima y Angular vuelve a consultar la API, también después de reconectarse.
- El motor de base de datos, mecanismo de replicación, infraestructura de jobs y entrega confiable de avisos se concretarán con el entorno de despliegue.

## Criterios de revisión

- SOLID y Clean Code se aplican a nombres, responsabilidades, dependencias y pruebas. Una regla de caducidad o elegibilidad debe tener un lugar común y verificable.
- La API protege operaciones y folios según identidad y permisos. Aplicar CSRF donde el navegador envíe credenciales automáticamente, escape contextual contra XSS, consultas parametrizadas y límites de solicitudes y conexiones.
- Probar casos de uso con dobles para los puertos. Verificar con integración la idempotencia, la concurrencia, el acceso por módulo, el retraso de réplica y el WebSocket. La auditoría del profesor revisará el código y la evidencia en los PR cuando el equipo comience a publicarlos.

Referencias de diseño. [Puertos y adaptadores](https://alistair.cockburn.us/hexagonal-architecture) y [CQRS](https://learn.microsoft.com/en-us/azure/architecture/patterns/cqrs).
