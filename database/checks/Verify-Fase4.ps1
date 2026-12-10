param([switch]$Docker, [switch]$SoloSql)
$ErrorActionPreference = 'Stop'
$sufijo = [Guid]::NewGuid().ToString('N').Substring(0, 12)
$basePrueba = "BancoSangreFase4_$sufijo"
$servidor = 'localhost'
$escucha = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$escucha.Start()
$uri = "http://127.0.0.1:$($escucha.LocalEndpoint.Port)"
$escucha.Stop()
$falso = 'Donador de verificacion'
$api = $null
$logApi = Join-Path ([IO.Path]::GetTempPath()) "$basePrueba-api.log"
$erroresApi = Join-Path ([IO.Path]::GetTempPath()) "$basePrueba-api-error.log"
function EjecutarEnSql([string]$base, [string]$sql) {
    if ($Docker) {
        $sql | docker exec -i banco-sangre-sqlserver /bin/bash -lc 'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d "$1"' _ $base
    } else {
        $sql | sqlcmd -S $servidor -d $base -E -C -b
    }
    if ($LASTEXITCODE) { throw 'Falló la operación de verificación en SQL Server.' }
}
try {
    foreach ($scriptSql in (Get-ChildItem database/sql -Filter '*.sql' | Sort-Object Name | Select-Object -ExpandProperty Name)) {
        EjecutarEnSql 'master' (Get-Content "database/sql/$scriptSql" -Raw).Replace('BancoSangreDb', $basePrueba)
    }
    EjecutarEnSql $basePrueba (Get-Content database/checks/Verify-Suministro.sql -Raw)
    $reservaConcurrente = @'
DECLARE @folio uniqueidentifier, @unidad uniqueidentifier, @actor uniqueidentifier = NEWID();
SELECT @folio = r.RequestUid, @unidad = u.UnitUid
FROM req.CompatibilityAssessment a
JOIN req.HospitalRequestLine l ON l.HospitalRequestLineId = a.HospitalRequestLineId
JOIN req.HospitalRequest r ON r.HospitalRequestId = l.HospitalRequestId
JOIN inv.BloodUnit u ON u.BloodUnitId = a.BloodUnitId
WHERE u.UnitNumber = 'CHECK-RACE'
ORDER BY r.RequestUid OFFSET {0} ROWS FETCH NEXT 1 ROWS ONLY;
DECLARE @lista nvarchar(max) = CONCAT(N'["', @unidad, N'"]');
BEGIN TRY
    EXEC req.ApplySupplyOperation 'RESERVAR', @folio, @lista, @actor;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51204 THROW;
END CATCH;
'@
    $ejecutor = ${function:EjecutarEnSql}.ToString()
    $trabajos = @(0, 1 | ForEach-Object {
        Start-Job -ArgumentList $ejecutor, $basePrueba, ($reservaConcurrente -f $_), $Docker.IsPresent -ScriptBlock {
            param($codigo, $base, $sql, $usarDocker)
            $servidor = 'localhost'
            $Docker = $usarDocker
            & ([scriptblock]::Create($codigo)) $base $sql
        }
    })
    try {
        if (@(Wait-Job -Job $trabajos -Timeout 30).Count -ne 2) { throw 'Dos intentos de reserva no terminaron a tiempo.' }
        Receive-Job -Job $trabajos -ErrorAction Stop
    } finally {
        Remove-Job -Job $trabajos -Force
    }
    EjecutarEnSql $basePrueba @'
IF (SELECT COUNT(*) FROM req.UnitReservation r JOIN inv.BloodUnit u ON u.BloodUnitId = r.BloodUnitId
    WHERE u.UnitNumber = 'CHECK-RACE' AND r.Status = 'ACTIVE') <> 1
    THROW 51909, 'La unidad debe tener exactamente una reserva activa.', 1;
PRINT 'SQL: dos sesiones compitieron por una sola unidad.';
'@
    if ($SoloSql) { return }
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = $uri
    $env:ConnectionStrings__BancoSangre = if ($Docker) {
        if (-not $env:MSSQL_SA_PASSWORD) { throw 'Configura MSSQL_SA_PASSWORD en el entorno de prueba.' }
        $quoted = $env:MSSQL_SA_PASSWORD.Replace('"', '""')
        'Server=127.0.0.1,14333;Database={0};User ID=sa;Password="{1}";Encrypt=true;TrustServerCertificate=true' -f $basePrueba, $quoted
    } else {
        "Server=$servidor;Database=$basePrueba;Integrated Security=true;Encrypt=true;TrustServerCertificate=true"
    }
    $env:Persistencia__OperadorDemoUid = [Guid]::NewGuid().ToString()
    $opcionesProceso = if ($IsWindows) { @{ WindowStyle = 'Hidden' } } else { @{} }
    $api = Start-Process dotnet -ArgumentList 'TAHI_BancoSangre/bin/Release/net10.0/TAHI_BancoSangre.dll' `
        -RedirectStandardOutput $logApi -RedirectStandardError $erroresApi -PassThru @opcionesProceso
    for ($i = 0; $i -lt 30; $i++) {
        try {
            Invoke-RestMethod "$uri/api/estado" -TimeoutSec 1 | Out-Null
            break
        } catch {
            if ($api.HasExited -or $i -eq 29) {
                Get-Content -LiteralPath $logApi, $erroresApi -Tail 30
                throw
            }
            Start-Sleep -Milliseconds 250
        }
    }
    function Enviar($ruta, $cuerpo, $esperado, $servicio = 'banco-sangre') {
        $r = Invoke-WebRequest "$uri/api/demo/$ruta" -Method Post -ContentType application/json `
            -Headers @{ 'X-Servicio-Simulado' = $servicio } -Body ($cuerpo | ConvertTo-Json -Compress) -SkipHttpErrorCheck -TimeoutSec 10
        if ($r.StatusCode -ne $esperado) {
            throw "$ruta devolvió $($r.StatusCode) en vez de $esperado. $($r.Content)"
        }
        $r.Content | ConvertFrom-Json
    }

    $inicioPeriodo = [DateTimeOffset]::UtcNow.AddMinutes(-1).ToString('o')
    $registro = Enviar 'donadores' @{ referencia = "Prueba-$sufijo"; nombre = $falso } 201
    $reintento = Enviar 'donadores' @{ referencia = "Prueba-$sufijo"; nombre = $falso } 200
    if ($registro.uid -ne $reintento.uid) { throw 'El UID no se conservó al reintentar.' }
    Enviar 'donadores' @{ referencia = "Prueba-$sufijo"; nombre = 'Otro nombre de prueba' } 409 | Out-Null
    $rutaDonador = "donadores/$($registro.uid)"
    $diferido = Enviar "$rutaDonador/evaluaciones" @{ decision = 'DEFERRED'; motivo = 'Prueba' } 201
    $ahora = [DateTimeOffset]::UtcNow.ToString('o')
    Enviar "$rutaDonador/extracciones" @{ evaluacionUid = $diferido.evaluacionUid; resultado = 'COMPLETED'; inicio = $ahora; fin = $ahora } 409 | Out-Null
    $evaluacion = Enviar "$rutaDonador/evaluaciones" @{ decision = 'ELIGIBLE' } 201
    $ahora = [DateTimeOffset]::UtcNow.ToString('o')
    $extraccion = @{ evaluacionUid = $evaluacion.evaluacionUid; resultado = 'INCOMPLETE'; inicio = $ahora; fin = $ahora }
    Enviar "$rutaDonador/extracciones" $extraccion 400 | Out-Null
    $extraccion.incidencia = 'Incidencia ficticia'
    $extraccion.destino = 'Destino de prueba'
    $creada = Enviar "$rutaDonador/extracciones" $extraccion 201
    Enviar "$rutaDonador/extracciones" $extraccion 409 | Out-Null
    $historial = Invoke-RestMethod "$uri/api/demo/$rutaDonador/historial"
    if ($historial.eventos.Count -ne 3 -or $historial.eventos[0].detalle -notmatch 'Incidencia ficticia') {
        throw 'El historial no contiene los resultados esperados.'
    }
    $desde = [Uri]::EscapeDataString($inicioPeriodo)
    $hasta = [Uri]::EscapeDataString([DateTimeOffset]::UtcNow.AddMinutes(1).ToString('o'))
    $estadisticas = Invoke-RestMethod "$uri/api/demo/donadores/estadisticas?desde=$desde&hasta=$hasta"
    if ($estadisticas.donadoresUnicos -ne 1 -or $estadisticas.evaluaciones -ne 2 -or $estadisticas.donaciones -ne 1) {
        throw 'Las estadísticas no coinciden.'
    }
    'Verificados por HTTP y SQL: alta, reintento, conflicto, evaluación diferida, extracción incompleta, historial y estadísticas.'
    $origen = [Guid]::NewGuid()
    $ubicacion = [Guid]::NewGuid()
    $revision = [Guid]::NewGuid()
    function EjecutarSql([string]$sql) {
        EjecutarEnSql $basePrueba $sql
    }
    EjecutarSql @"
SET NOCOUNT ON;
INSERT cat.LaboratoryTestType (TestCode, DisplayName) VALUES ('FICTICIA',N'Prueba de integración');
INSERT inv.StorageLocation (LocationUid, LocationCode, DisplayName, LocationType)
VALUES ('$ubicacion','PRUEBA',N'Prueba','ROOM');
INSERT cat.PreservationPolicy (ComponentCode, ProductVariantCode, PolicyVersion, MinimumCelsius,
    MaximumCelsius, EffectiveFromUtc, ApprovalReference)
VALUES ('ERITROCITOS','DEMO','V1',0,1,DATEADD(day,-1,SYSUTCDATETIME()),N'Fixture sin uso clínico');
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
SELECT '$origen','ORIGEN','ERITROCITOS','DEMO',PreservationPolicyId, DATEADD(day,-1,SYSUTCDATETIME()),
    DATEADD(day,7,SYSUTCDATETIME()),'PENDING_TESTS',
    (SELECT StorageLocationId FROM inv.StorageLocation WHERE LocationUid='$ubicacion'),NEWID()
FROM cat.PreservationPolicy WHERE ProductVariantCode='DEMO';
"@
    $muestra = [Guid]::NewGuid().ToString()
    $datosMuestra = @{ uid = $muestra; origen = 'donacion'; origenUid = $creada.extraccionUid; tipo = 'DEMO'; fecha = $ahora }
    Enviar 'laboratorio/muestras' $datosMuestra 401 'urgencias' | Out-Null
    Enviar 'laboratorio/muestras' $datosMuestra 201 | Out-Null
    Enviar 'laboratorio/muestras' $datosMuestra 409 | Out-Null
    $rutaResultado = "laboratorio/muestras/$muestra/resultados"
    $resultado = Enviar $rutaResultado @{ prueba = 'FICTICIA'; resultado = 'ORIGINAL'; final = $true } 201
    Enviar $rutaResultado @{ prueba = 'FICTICIA'; resultado = 'CORREGIDO'; final = $true; sustituyeUid = $resultado.uid; motivo = 'Corrección de prueba' } 201 | Out-Null
    Enviar $rutaResultado @{ prueba = 'FICTICIA'; resultado = 'OBSOLETO'; final = $true; sustituyeUid = $resultado.uid; motivo = 'Prueba' } 409 | Out-Null
    $derivado = Enviar "inventario/unidades/$origen/componentes" @{
        numero = 'DERIVADO'; componente = 'ERITROCITOS'; variante = 'DEMO'; versionPolitica = 'V1'
        ubicacionUid = $ubicacion; caducidad = [DateTimeOffset]::UtcNow.AddDays(1).ToString('o')
    } 201
    $rutaUnidad = "inventario/unidades/$($derivado.uid)"
    Enviar "$rutaUnidad/liberacion" @{ revisionUid = $revision } 409 | Out-Null
    EjecutarSql @"
SET NOCOUNT ON;
UPDATE inv.BloodUnit SET ABOGroup='O', RhD='POS', BloodGroupVerifiedAtUtc=SYSUTCDATETIME() WHERE UnitUid='$($derivado.uid)';
INSERT inv.UnitReleaseReview (ReviewUid, BloodUnitId, ApprovedUnitVersion, ApprovedByUid, ApprovedAtUtc,
    ValidUntilUtc, ApprovalReference)
SELECT '$revision', BloodUnitId, RowVersion, NEWID(), SYSUTCDATETIME(), DATEADD(hour,1,SYSUTCDATETIME()),N'Fixture'
FROM inv.BloodUnit WHERE UnitUid='$($derivado.uid)';
"@
    Enviar "$rutaUnidad/liberacion" @{ revisionUid = $revision } 204 | Out-Null
    $h = @{ 'X-Servicio-Simulado' = 'banco-sangre' }
    $stock = Invoke-RestMethod "$uri/api/demo/disponibilidad?componente=ERITROCITOS" -Headers $h
    if ($stock.disponibles -ne 1) { throw 'La unidad liberada no aparece en la disponibilidad.' }
    $solicitudes = @(
        Enviar 'solicitudes' @{ uidSolicitudOrigen = [Guid]::NewGuid(); uidPaciente = [Guid]::NewGuid()
            componente = 'ERITROCITOS'; prioridad = 'NORMAL'; cantidad = 1 } 201 'urgencias'
        Enviar 'solicitudes' @{ uidSolicitudOrigen = [Guid]::NewGuid(); uidPaciente = [Guid]::NewGuid()
            componente = 'ERITROCITOS'; prioridad = 'NORMAL'; cantidad = 1 } 201 'urgencias'
    )
    foreach ($solicitud in $solicitudes) {
        $solicitudUid = [Guid]::ParseExact($solicitud.folio.Substring(4), 'N')
        $muestraCruce = [Guid]::NewGuid()
        Enviar 'laboratorio/muestras' @{ uid = $muestraCruce; origen = 'solicitud'; origenUid = $solicitudUid
            tipo = 'DEMO'; fecha = $ahora } 201 | Out-Null
        Enviar "suministro/solicitudes/$($solicitud.folio)/unidades/$($derivado.uid)/cruce" @{
            uidMuestra = $muestraCruce; compatible = $true; responsable = 'Operador de verificación' } 200 | Out-Null
    }
    $cliente = [System.Net.Http.HttpClient]::new()
    try {
        $cliente.DefaultRequestHeaders.Add('X-Servicio-Simulado', 'banco-sangre')
        $tareas = @($solicitudes | ForEach-Object {
            $cliente.PostAsync("$uri/api/demo/suministro/solicitudes/$($_.folio)/reservas/$($derivado.uid)", $null)
        })
        $codigos = @($tareas | ForEach-Object { [int]$_.GetAwaiter().GetResult().StatusCode })
        if (($codigos | Sort-Object) -join ',' -ne '200,409') { throw "Se esperaba una reserva ganadora. Respuestas $codigos" }
        $ganadora = $solicitudes[[Array]::IndexOf($codigos, 200)].folio
    } finally {
        $cliente.Dispose()
    }
    $bloqueo = Enviar "$rutaUnidad/bloqueos" @{ codigo = 'PRUEBA'; motivo = 'Bloqueo de verificación' } 200
    if ([string]$bloqueo.solicitudesAfectadas[0] -ne [string][Guid]::ParseExact($ganadora.Substring(4), 'N')) {
        throw 'El bloqueo no devuelve la solicitud reservada.'
    }
    Enviar "suministro/solicitudes/$ganadora/entregas" @{
        uidOperacionOrigen = [Guid]::NewGuid(); unidades = @($derivado.uid) } 409 | Out-Null
    'Verificados: disponibilidad primaria, dos reservas concurrentes y rechazo de entrega tras el bloqueo.'
    EjecutarSql "IF EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid='$($derivado.uid)') THROW 51199,'Unidad bloqueada disponible',1;"
    $reporte = @{ origenUid = [Guid]::NewGuid(); tipo = 'EVENTO'; descripcion = 'Reporte ficticio' }
    $rutaReportes = 'hemovigilancia/reportes'
    $reporteConUnidad = $reporte.Clone()
    $reporteConUnidad.unidades = @($derivado.uid)
    Enviar $rutaReportes $reporteConUnidad 409 'urgencias' | Out-Null
    $altaReporte = Enviar $rutaReportes $reporte 201 'urgencias'
    $reporteRepetido = Enviar $rutaReportes $reporte 200 'urgencias'
    if ($altaReporte.uid -ne $reporteRepetido.uid) { throw 'El UID del reporte no se conservó.' }
    $rutaReporte = "$rutaReportes/$($altaReporte.uid)"
    $seguimiento = @{ hallazgos = 'Hallazgo ficticio'; acciones = 'Acción ficticia'; pendiente = $true }
    Enviar "$rutaReporte/seguimientos" $seguimiento 201 | Out-Null
    Enviar "$rutaReporte/cierre" @{ resolucion = 'Resolución ficticia' } 409 | Out-Null
    $seguimiento.pendiente = $false
    Enviar "$rutaReporte/seguimientos" $seguimiento 201 | Out-Null
    Enviar "$rutaReporte/cierre" @{ resolucion = 'Resolución ficticia' } 204 | Out-Null
    Enviar "$rutaReporte/seguimientos" $seguimiento 409 | Out-Null
    'Verificados por HTTP y SQL: muestras, corrección de resultados, procesamiento, liberación, bloqueo y hemovigilancia.'
} finally {
    if ($api -and -not $api.HasExited) { Stop-Process -Id $api.Id }
    Remove-Item -LiteralPath $logApi, $erroresApi -ErrorAction SilentlyContinue
    EjecutarEnSql 'master' "IF DB_ID(N'$basePrueba') IS NOT NULL BEGIN ALTER DATABASE [$basePrueba] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$basePrueba]; END"
}
