using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Dominio.Donadores;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class DonadoresSqlServer(string primaria, Guid operador) : IDonadores
{
    public async Task<Registro<Donador>> RegistrarOLocalizarAsync(
        string referencia, string nombre, CancellationToken token)
    {
        const string sql = """
            SET XACT_ABORT ON;
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            SET ANSI_PADDING ON;
            SET ANSI_WARNINGS ON;
            SET ARITHABORT ON;
            SET CONCAT_NULL_YIELDS_NULL ON;
            SET NUMERIC_ROUNDABORT OFF;

            BEGIN TRANSACTION;
            DECLARE @uid uniqueidentifier, @nombreExistente nvarchar(128);

            SELECT @uid = DonorUid, @nombreExistente = GivenNames
            FROM don.Donor WITH (UPDLOCK, HOLDLOCK)
            WHERE RegistrationReference = @referencia;

            IF @uid IS NULL
            BEGIN
                DECLARE @insertado table (Uid uniqueidentifier);
                INSERT don.Donor (RegistrationReference, GivenNames, CreatedByUid)
                    OUTPUT inserted.DonorUid INTO @insertado (Uid)
                    VALUES (@referencia, @nombre, @operador);
                SELECT @uid = Uid FROM @insertado;
            END;

            COMMIT TRANSACTION;
            SELECT @uid, @nombreExistente;
            """;

        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@referencia", SqlDbType.NVarChar, 64).Value = referencia;
        comando.Parameters.Add("@nombre", SqlDbType.NVarChar, 128).Value = nombre;
        comando.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
        await conexion.OpenAsync(token);
        await using var resultado = await comando.ExecuteReaderAsync(token);
        await resultado.ReadAsync(token);

        var previo = resultado.IsDBNull(1) ? null : resultado.GetString(1);
        var estado = previo is null ? EstadoRegistro.Creado
            : string.Equals(previo, nombre, StringComparison.OrdinalIgnoreCase)
                ? EstadoRegistro.Existente : EstadoRegistro.Conflicto;
        return new Registro<Donador>(estado, new Donador(resultado.GetGuid(0), referencia, previo ?? nombre));
    }

    public async Task<HistorialDonador?> ConsultarHistorialAsync(Guid uid, CancellationToken token)
    {
        const string sql = """
            SELECT RegistrationReference, GivenNames FROM don.Donor
            WHERE DonorUid = @uid AND RegistrationReference IS NOT NULL;

            SELECT Tipo, Fecha, Codigo, Detalle, EventoUid
            FROM (
                SELECT N'Evaluación' AS Tipo, e.EvaluatedAtUtc AS Fecha, e.Decision AS Codigo,
                    e.DecisionReason AS Detalle, e.EvaluationUid AS EventoUid
                FROM don.DonorEvaluation AS e
                INNER JOIN don.Donor AS d ON d.DonorId = e.DonorId
                WHERE d.DonorUid = @uid
                UNION ALL
                SELECT N'Donación', a.StartedAtUtc, a.Outcome,
                    NULLIF(CONCAT_WS(N' | ', a.Notes, a.CollectionDisposition), N''), a.DonationUid
                FROM don.Donation AS a
                INNER JOIN don.Donor AS d ON d.DonorId = a.DonorId
                WHERE d.DonorUid = @uid
            ) AS eventos
            ORDER BY Fecha DESC, Tipo, EventoUid;
            """;

        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@uid", SqlDbType.UniqueIdentifier).Value = uid;
        await conexion.OpenAsync(token);
        await using var resultado = await comando.ExecuteReaderAsync(token);
        if (!await resultado.ReadAsync(token))
        {
            return null;
        }

        var donador = new Donador(uid, resultado.GetString(0), resultado.GetString(1));
        var eventos = new List<EventoDonador>();
        await resultado.NextResultAsync(token);
        while (await resultado.ReadAsync(token))
        {
            var fecha = DateTime.SpecifyKind(resultado.GetDateTime(1), DateTimeKind.Utc);
            var detalle = resultado.GetString(2);
            if (!resultado.IsDBNull(3))
            {
                detalle += $": {resultado.GetString(3)}";
            }

            eventos.Add(new EventoDonador(resultado.GetString(0), fecha, detalle)
            {
                Uid = resultado.GetGuid(4),
                Codigo = resultado.GetString(2)
            });
        }

        return new HistorialDonador(donador, eventos.AsReadOnly());
    }
}
