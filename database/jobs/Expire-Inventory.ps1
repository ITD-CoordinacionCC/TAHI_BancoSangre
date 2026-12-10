param(
    [Parameter(Mandatory)] [string]$Servidor,
    [Parameter(Mandatory)] [Guid]$OperadorUid,
    [string]$UsuarioSql
)
$ErrorActionPreference = 'Stop'
if ($OperadorUid -eq [Guid]::Empty) { throw 'Configura el UID del proceso de caducidad.' }
$autenticacion = if ($UsuarioSql) {
    if (-not $env:SQLCMDPASSWORD) { throw 'Configura SQLCMDPASSWORD para la cuenta del job.' }
    @('-U', $UsuarioSql)
} else {
    @('-E')
}
sqlcmd -S $Servidor -d BancoSangreDb @autenticacion -b -l 10 -t 30 -Q "EXEC inv.ExpireBloodUnits @operador = '$OperadorUid';"
exit $LASTEXITCODE
