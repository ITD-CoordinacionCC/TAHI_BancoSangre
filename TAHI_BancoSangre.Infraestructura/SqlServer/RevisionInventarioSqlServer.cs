using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion.Inventario;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class RevisionInventarioSqlServer(string primaria) : IRevisionInventario
{
    public async Task<long> ConsultarAsync(CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand("SELECT Revision FROM intg.InventoryRevision WHERE Id = 1;", conexion);
        await conexion.OpenAsync(token);
        return (long)(await comando.ExecuteScalarAsync(token))!;
    }
}
