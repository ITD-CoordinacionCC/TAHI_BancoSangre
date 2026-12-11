using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Inventario;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class RegistroRevisionLiberacionSqlServer(string primaria, Guid actor, string protocolo, string pruebaAbo, string pruebaRh)
    : IRegistroRevisionLiberacion
{
    public async Task<Guid> RegistrarAsync(RegistrarRevisionLiberacion revision, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand("inv.RecordReleaseReview", conexion) { CommandType = CommandType.StoredProcedure };
        comando.Parameters.Add("@unidad", SqlDbType.UniqueIdentifier).Value = revision.UnidadUid;
        comando.Parameters.Add("@revision", SqlDbType.UniqueIdentifier).Value = revision.RevisionUid;
        comando.Parameters.Add("@actor", SqlDbType.UniqueIdentifier).Value = actor;
        comando.Parameters.Add("@abo", SqlDbType.UniqueIdentifier).Value = revision.ResultadoAboUid;
        comando.Parameters.Add("@rh", SqlDbType.UniqueIdentifier).Value = revision.ResultadoRhUid;
        comando.Parameters.Add("@validaHasta", SqlDbType.DateTime2).Value = revision.ValidaHasta.UtcDateTime;
        comando.Parameters.Add("@referencia", SqlDbType.NVarChar, 200).Value = revision.Referencia!;
        comando.Parameters.Add("@protocolo", SqlDbType.VarChar, 40).Value = protocolo;
        comando.Parameters.Add("@pruebaAbo", SqlDbType.VarChar, 40).Value = pruebaAbo;
        comando.Parameters.Add("@pruebaRh", SqlDbType.VarChar, 40).Value = pruebaRh;
        try
        {
            await conexion.OpenAsync(token);
            await comando.ExecuteNonQueryAsync(token);
            return revision.RevisionUid;
        }
        catch (SqlException error) when (error.Number == 51120)
        {
            throw new RecursoNoEncontrado("No se encontró la unidad.");
        }
        catch (SqlException error) when (error.Number is 51124 or 51125)
        {
            throw new ConflictoSuministro("La revisión requiere una unidad pendiente y vigente, resultados finales válidos y una referencia aprobada.");
        }
    }
}
