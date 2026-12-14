using MediatR;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Integracion;

internal static partial class EndpointsPersonal
{
    private static void MapearDevolucionesYHemovigilancia(RouteGroupBuilder rutas, string? protocolo)
    {
        var devoluciones = rutas.MapGroup("/devoluciones");
        devoluciones.MapGet("/{uid:guid}", async (Guid uid, ISender sender, CancellationToken token) =>
        {
            var resultado = await sender.Send(new ConsultarDevolucion(uid), token);
            return resultado is null ? Results.NotFound() : Results.Ok(resultado);
        }).RequireAuthorization("consultar-devolucion");
        devoluciones.MapPost("/{uid:guid}/recepcion", async (Guid uid, RecibirDevolucionEntrada entrada,
            ISender sender, CancellationToken token) =>
        {
            var nueva = await sender.Send(new RecibirDevolucion(uid, entrada.OperacionUid, entrada.Condicion), token);
            return Results.Json(new { uid, estado = "recibida_en_revision" }, statusCode: nueva ? 201 : 200);
        }).RequireAuthorization(PermisosPersonal.Devoluciones);
        if (protocolo is not null)
            devoluciones.MapPost("/{uid:guid}/resolucion", async (Guid uid, ResolverDevolucionEntrada entrada,
                ISender sender, CancellationToken token) =>
            {
                var resultado = await sender.Send(new ResolverDevolucion(uid, entrada.OperacionUid,
                    entrada.Disposicion, entrada.Motivo, entrada.Evidencia, protocolo), token);
                return Results.Json(resultado.Dato, statusCode: resultado.Estado == EstadoRegistro.Creado ? 201 : 200);
            }).RequireAuthorization(PermisosPersonal.ResolverDevolucion);

        var reportes = rutas.MapGroup("/hemovigilancia/reportes").RequireAuthorization(PermisosPersonal.Hemovigilancia);
        reportes.MapPost("/{uid:guid}/seguimientos", async (Guid uid, SeguimientoAdversoEntrada entrada,
            ISender sender, CancellationToken token) =>
        {
            var seguimientoUid = await sender.Send(new RegistrarSeguimientoAdverso(uid, entrada.Hallazgos,
                entrada.Acciones, entrada.Pendiente, entrada.Unidades), token);
            return Results.Json(new { uid = seguimientoUid }, statusCode: 201);
        });
        reportes.MapPost("/{uid:guid}/cierre", async (Guid uid, CierreAdversoEntrada entrada,
            ISender sender, CancellationToken token) =>
        {
            await sender.Send(new CerrarEventoAdverso(uid, entrada.Resolucion), token);
            return Results.NoContent();
        });
    }

    private static void MapearProcesamiento(RouteGroupBuilder rutas, bool revisionLiberacion)
    {
        rutas.MapPost("/inventario/ingresos", async (IngresarUnidadSql entrada, ISender sender, CancellationToken token) =>
            Results.Json(await sender.Send(entrada, token), statusCode: 201)).RequireAuthorization(PermisosPersonal.Inventario);

        var unidades = rutas.MapGroup("/inventario/unidades/{uid:guid}");
        unidades.MapPost("/componentes", async (Guid uid, ComponenteEntrada entrada, ISender sender, CancellationToken token) =>
        {
            var componenteUid = await sender.Send(new ProcesarComponente(uid, entrada.Numero, entrada.Componente,
                entrada.Variante, entrada.VersionPolitica, entrada.UbicacionUid, entrada.Caducidad), token);
            return Results.Json(new { uid = componenteUid }, statusCode: 201);
        }).RequireAuthorization(PermisosPersonal.Inventario);

        unidades.MapPost("/bloqueos", async (Guid uid, BloqueoComponenteEntrada entrada, ISender sender, CancellationToken token) =>
        {
            var solicitudesAfectadas = await sender.Send(new BloquearComponente(uid, entrada.Codigo, entrada.Motivo), token);
            return Results.Ok(new { solicitudesAfectadas });
        }).RequireAuthorization(PermisosPersonal.Inventario);

        if (revisionLiberacion)
            unidades.MapPut("/revisiones-liberacion/{revision:guid}", async (Guid uid, Guid revision, RevisionLiberacionEntrada entrada,
                ISender sender, CancellationToken token) =>
                Results.Ok(new { uid = await sender.Send(new RegistrarRevisionLiberacion(uid, revision, entrada.ResultadoAboUid,
                    entrada.ResultadoRhUid, entrada.ValidaHasta, entrada.Referencia), token) }))
                .RequireAuthorization(PermisosPersonal.RegistrarRevisionLiberacion);

        unidades.MapPost("/liberacion", async (Guid uid, LiberacionComponenteEntrada entrada, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new LiberarComponente(uid, entrada.RevisionUid), token);
            return Results.NoContent();
        }).RequireAuthorization(PermisosPersonal.Revision);
    }

    private static void MapearLiberacionUrgente(RouteGroupBuilder rutas)
    {
        rutas.MapPost("/solicitudes/{folio}/liberaciones-anticipadas", async (string folio, LiberacionUrgenteEntrada entrada,
            ISender sender, CancellationToken token) =>
        {
            var registro = await sender.Send(new SolicitarLiberacionAnticipadaDemo(folio, entrada.OperacionUid,
                entrada.Motivo, entrada.Unidades), token);
            return Results.Json(registro.Dato, statusCode: registro.Estado == EstadoRegistro.Creado ? 201 : 200);
        }).RequireAuthorization(PermisosPersonal.SolicitarLiberacionUrgente);
        rutas.MapPost("/liberaciones-anticipadas/{uid:guid}/autorizacion", async (Guid uid, ISender sender, CancellationToken token) =>
        {
            var registro = await sender.Send(new AutorizarLiberacionAnticipadaDemo(uid), token);
            return Results.Json(registro.Dato, statusCode: registro.Estado == EstadoRegistro.Creado ? 201 : 200);
        }).RequireAuthorization(PermisosPersonal.AutorizarLiberacionUrgente);
        rutas.MapGet("/liberaciones-anticipadas/{uid:guid}", async (Guid uid, ISender sender, CancellationToken token) =>
        {
            var detalle = await sender.Send(new ConsultarLiberacionAnticipadaDemo(uid), token);
            return detalle is null ? Results.NotFound() : Results.Ok(detalle);
        }).RequireAuthorization("consultar-liberacion-urgente");
    }

    private sealed record LiberacionUrgenteEntrada(Guid OperacionUid, string? Motivo, Guid[]? Unidades);
    private sealed record ResolverDevolucionEntrada(Guid OperacionUid, string? Disposicion, string? Motivo, string? Evidencia);
    private sealed record RecibirDevolucionEntrada(Guid OperacionUid, string? Condicion);
    private sealed record SeguimientoAdversoEntrada(string? Hallazgos, string? Acciones, bool Pendiente, Guid[]? Unidades);
    private sealed record CierreAdversoEntrada(string? Resolucion);
    private sealed record ComponenteEntrada(string? Numero, string? Componente, string? Variante,
        string? VersionPolitica, Guid UbicacionUid, DateTimeOffset Caducidad);
    private sealed record BloqueoComponenteEntrada(string? Codigo, string? Motivo);
    private sealed record LiberacionComponenteEntrada(Guid RevisionUid);
    private sealed record RevisionLiberacionEntrada(Guid ResultadoAboUid, Guid ResultadoRhUid, DateTimeOffset ValidaHasta, string? Referencia);
}
