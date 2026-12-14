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
$avisos = $null
$logApi = Join-Path ([IO.Path]::GetTempPath()) "$basePrueba-api.log"
$erroresApi = Join-Path ([IO.Path]::GetTempPath()) "$basePrueba-api-error.log"
$logAvisos = Join-Path ([IO.Path]::GetTempPath()) "$basePrueba-avisos.log"
$erroresAvisos = Join-Path ([IO.Path]::GetTempPath()) "$basePrueba-avisos-error.log"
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
    EjecutarEnSql $basePrueba @'
BEGIN TRY
    DECLARE @folio uniqueidentifier = NEWID(), @operacion uniqueidentifier = NEWID(), @actor uniqueidentifier = NEWID();
    EXEC req.CancelSupplyRequest 'URGENCIAS', @folio, @operacion, N'Prueba', @actor;
    THROW 51919, 'Debió rechazarse un folio inexistente.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51201 THROW;
END CATCH;
'@
    EjecutarEnSql $basePrueba (Get-Content database/checks/Verify-Suministro.sql -Raw)
    EjecutarEnSql $basePrueba (Get-Content database/checks/Verify-ControlOperativo.sql -Raw)
    EjecutarEnSql $basePrueba @'
DECLARE @id uniqueidentifier='40000000-0000-4000-8000-000000000001',
    @area uniqueidentifier='40000000-0000-4000-8000-000000000002',
    @actor uniqueidentifier='40000000-0000-4000-8000-000000000003';
DECLARE @peticion nvarchar(max)=N'{"borradorId":"40000000-0000-4000-8000-000000000001","areaSolicitanteId":"40000000-0000-4000-8000-000000000002","moduloOrigen":"BS","prioridad":"NORMAL","partidas":[{"clave":"BOLSA","cantidad":20}]}';
DECLARE @partidas nvarchar(max)=N'[{"clave":"BOLSA","cantidad":20,"unidadBase":"PZA"}]';
CREATE USER BorradorPrueba WITHOUT LOGIN;
ALTER ROLE BancoSangreApplicationRole ADD MEMBER BorradorPrueba;
EXECUTE AS USER = 'BorradorPrueba';
EXEC wh.SaveWarehouseDraft @id, @area, 'NORMAL', @peticion, @partidas, @actor;
EXEC wh.SaveWarehouseDraft @id, @area, 'NORMAL', @peticion, @partidas, @actor;
SET @peticion = REPLACE(@peticion, '"cantidad":20', '"cantidad":25');
SET @partidas = REPLACE(@partidas, '"cantidad":20', '"cantidad":25');
EXEC wh.SaveWarehouseDraft @id, @area, 'NORMAL', @peticion, @partidas, @actor;
BEGIN TRY
    EXEC wh.SaveWarehouseDraft @id, @area, 'URGENTE', @peticion, @partidas, @actor;
    THROW 51947, 'No debe guardarse una petición que difiera de sus datos.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51330 THROW;
END CATCH;
REVERT;
IF (SELECT COUNT(*) FROM wh.WarehouseRequisition WHERE DraftUid=@id AND Status='DRAFT') <> 1
    OR (SELECT COUNT(*) FROM wh.WarehouseRequisitionLine l JOIN wh.WarehouseRequisition r
        ON r.WarehouseRequisitionId=l.WarehouseRequisitionId WHERE r.DraftUid=@id AND l.Quantity=25) <> 1
    THROW 51945, 'El borrador o sus partidas se duplicaron.', 1;
EXECUTE AS USER = 'BorradorPrueba';
EXEC wh.PrepareWarehouseSend @id, @actor;
EXEC wh.PrepareWarehouseSend @id, @actor;
BEGIN TRY
    EXEC wh.SaveWarehouseDraft @id, @area, 'NORMAL', @peticion, @partidas, @actor;
    THROW 51946, 'No debe modificarse un borrador confirmado.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51331 THROW;
END CATCH;
EXEC wh.RecordWarehouseSendResult @borrador=@id, @estado='PENDING_CONFIRMATION', @actor=@actor;
EXEC wh.RecordWarehouseSendResult @borrador=@id, @estado='REGISTERED',
    @almacenUid='40000000-0000-4000-8000-000000000004', @folio=N'ALM-PRUEBA', @http=201, @actor=@actor;
EXEC wh.RecordWarehouseSendResult @borrador=@id, @estado='PENDING_CONFIRMATION', @actor=@actor;
DECLARE @idRevision uniqueidentifier='40000000-0000-4000-8000-000000000005';
DECLARE @peticionRevision nvarchar(max)=REPLACE(@peticion, CONVERT(varchar(36),@id), CONVERT(varchar(36),@idRevision));
EXEC wh.SaveWarehouseDraft @idRevision, @area, 'NORMAL', @peticionRevision, @partidas, @actor;
EXEC wh.PrepareWarehouseSend @idRevision, @actor;
EXEC wh.RecordWarehouseSendResult @borrador=@idRevision, @estado='REQUIRES_REVIEW', @http=409, @actor=@actor;
EXEC wh.RecordWarehouseSendResult @borrador=@idRevision, @estado='REGISTERED',
    @almacenUid='40000000-0000-4000-8000-000000000006', @folio=N'ALM-TARDIO', @http=201, @actor=@actor;
REVERT;
IF NOT EXISTS (SELECT 1 FROM wh.WarehouseRequisition WHERE DraftUid=@id AND Status='REGISTERED'
        AND WarehouseFolio=N'ALM-PRUEBA' AND ConfirmedByUid=@actor AND ConfirmedAtUtc IS NOT NULL)
    OR (SELECT COUNT(*) FROM audit.AuditEvent WHERE EntityUid=@id AND ActionCode='WAREHOUSE_SEND_CONFIRMED') <> 1
    THROW 51949, 'La confirmación o el acuse idempotente no se conservaron.', 1;
IF NOT EXISTS (SELECT 1 FROM wh.WarehouseRequisition WHERE DraftUid=@idRevision AND Status='REQUIRES_REVIEW'
        AND WarehouseFolio=N'ALM-TARDIO' AND LastFailureCode='REVIEW_REQUIRED')
    THROW 51950, 'Una respuesta tardía no debe ocultar un conflicto pendiente de revisión.', 1;
PRINT 'Verificado: borrador editable, petición congelada y acuse protegido ante respuestas tardías.';
'@
    EjecutarEnSql $basePrueba @'
CREATE USER CaducidadPrueba WITHOUT LOGIN;
ALTER ROLE BancoSangreExpirationJobRole ADD MEMBER CaducidadPrueba;
EXECUTE AS USER = 'CaducidadPrueba';
IF HAS_PERMS_BY_NAME('req.HospitalRequest', 'OBJECT', 'SELECT') <> 0
    THROW 51931, 'La cuenta de caducidad no debe leer solicitudes.', 1;
EXEC inv.ExpireBloodUnits @operador = '20000000-0000-4000-8000-000000000001';
REVERT;
'@
    if ($Docker) {
        EjecutarEnSql $basePrueba @'
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
SELECT '30000000-0000-4000-8000-000000000001', 'CHECK-JOB', 'ERITROCITOS', 'CHECK-SUM', PreservationPolicyId,
    DATEADD(day,-2,SYSUTCDATETIME()), DATEADD(day,-1,SYSUTCDATETIME()), 'PENDING_TESTS',
    (SELECT StorageLocationId FROM inv.StorageLocation WHERE LocationCode='CHECK-SUM'), NEWID()
FROM cat.PreservationPolicy WHERE ProductVariantCode='CHECK-SUM';
'@
        $resultadoJob = Get-Content database/jobs/run-expiration.sh -Raw | docker exec -i `
            -e MSSQL_CADUCIDAD_USUARIO=sa -e MSSQL_CADUCIDAD_SERVIDOR=localhost `
            -e MSSQL_CADUCIDAD_INTERVALO_SEGUNDOS=10 -e MSSQL_CADUCIDAD_DATABASE=$basePrueba `
            -e MSSQL_CADUCIDAD_OPERADOR_UID=20000000-0000-4000-8000-000000000001 `
            banco-sangre-sqlserver /bin/bash -lc 'export MSSQL_CADUCIDAD_PASSWORD="$MSSQL_SA_PASSWORD"; timeout 12s bash -s'
        if ($LASTEXITCODE -ne 124 -or ($resultadoJob -join "`n") -notmatch 'Unidades vencidas procesadas: 1') {
            throw 'El proceso automático de caducidad no completó la prueba.'
        }
        EjecutarEnSql $basePrueba @'
IF NOT EXISTS (SELECT 1 FROM inv.BloodUnit WHERE UnitUid = '30000000-0000-4000-8000-000000000001' AND Status = 'EXPIRED')
    OR (SELECT COUNT(*) FROM audit.AuditEvent WHERE EntityUid = '30000000-0000-4000-8000-000000000001' AND ActionCode = 'UNIT_EXPIRED') <> 1
    THROW 51932, 'El proceso automático no conservó el estado o la auditoría.', 1;
PRINT 'Verificado: proceso periódico de caducidad y cuenta de permisos limitados.';
'@
    }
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
    $env:Demostracion__LimitePorMinuto = '200'
    $env:ASPNETCORE_URLS = $uri
    $env:ConnectionStrings__BancoSangre = if ($Docker) {
        if (-not $env:MSSQL_SA_PASSWORD) { throw 'Configura MSSQL_SA_PASSWORD en el entorno de prueba.' }
        $quoted = $env:MSSQL_SA_PASSWORD.Replace('"', '""')
        'Server=127.0.0.1,14333;Database={0};User ID=sa;Password="{1}";Encrypt=true;TrustServerCertificate=true' -f $basePrueba, $quoted
    } else {
        "Server=$servidor;Database=$basePrueba;Integrated Security=true;Encrypt=true;TrustServerCertificate=true"
    }
    # Las lecturas también deben usar la base temporal, no los secretos locales.
    $env:ConnectionStrings__BancoSangreLectura = $env:ConnectionStrings__BancoSangre
    $env:Persistencia__OperadorDemoUid = [Guid]::NewGuid().ToString()
    $env:Demostracion__OperacionesClinicas = 'true'
    $env:Demostracion__MedicoUrgenciasUid = [Guid]::NewGuid().ToString()
    $env:Avisos__Clave = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
    $env:BANCO_SANGRE_TEST_ALMACEN_SQL = $env:ConnectionStrings__BancoSangre
    try {
        dotnet test TAHI_BancoSangre.Tests --configuration Release --no-build --no-restore `
            --filter 'FullyQualifiedName~AlmacenSqlTemporalTests|FullyQualifiedName~DonadoresSqlTemporalTests' --verbosity quiet
        if ($LASTEXITCODE) { throw 'Fallaron las pruebas de persistencia con SQL temporal.' }
    } finally {
        Remove-Item Env:BANCO_SANGRE_TEST_ALMACEN_SQL -ErrorAction SilentlyContinue
    }
    $opcionesProceso = if ($env:OS -eq 'Windows_NT') { @{ WindowStyle = 'Hidden' } } else { @{} }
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
    $puertoAvisos = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $puertoAvisos.Start()
    $numeroPuertoAvisos = $puertoAvisos.LocalEndpoint.Port
    $puertoAvisos.Stop()
    $env:Avisos__Api = $uri
    $env:Avisos__Origen = 'http://localhost:4200'
    $avisos = Start-Process dotnet -ArgumentList 'TAHI_BancoSangre.Avisos/bin/Release/net10.0/TAHI_BancoSangre.Avisos.dll', '--urls', "http://127.0.0.1:$numeroPuertoAvisos" `
        -RedirectStandardOutput $logAvisos -RedirectStandardError $erroresAvisos -PassThru @opcionesProceso
    for ($i = 0; $i -lt 40; $i++) {
        if ($avisos.HasExited) { Get-Content -LiteralPath $logAvisos, $erroresAvisos -Tail 30; throw 'El servicio de avisos no inició.' }
        $sonda = [System.Net.Sockets.TcpClient]::new()
        try { $sonda.Connect('127.0.0.1', $numeroPuertoAvisos); break }
        catch { if ($i -eq 39) { throw 'El servicio de avisos no respondió.' }; Start-Sleep -Milliseconds 250 }
        finally { $sonda.Dispose() }
    }
    function Enviar($ruta, $cuerpo, $esperado, $servicio = 'banco-sangre') {
        Add-Type -AssemblyName System.Net.Http
        $http = [System.Net.Http.HttpClient]::new()
        $http.Timeout = [TimeSpan]::FromSeconds(10)
        $http.DefaultRequestHeaders.Add('X-Servicio-Simulado', $servicio)
        $contenido = [System.Net.Http.StringContent]::new(($cuerpo | ConvertTo-Json -Compress -Depth 10),
            [System.Text.Encoding]::UTF8, 'application/json')
        try {
            $respuesta = $http.PostAsync("$uri/api/demo/$ruta", $contenido).GetAwaiter().GetResult()
            try {
                $texto = $respuesta.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                if ([int]$respuesta.StatusCode -ne $esperado) {
                    Get-Content -LiteralPath $logApi -Tail 8
                    throw "$ruta devolvió $([int]$respuesta.StatusCode) en vez de $esperado. $texto"
                }
                if ($texto) { $texto | ConvertFrom-Json }
            } finally { $respuesta.Dispose() }
        } finally {
            $contenido.Dispose()
            $http.Dispose()
        }
    }

    $uidBorrador = [Guid]::NewGuid().ToString()
    $areaBorrador = [Guid]::NewGuid().ToString()
    $datosBorrador = @{ areaSolicitanteId=$areaBorrador; prioridad='NORMAL';
        partidas=@(@{ clave='BOL-RECOL-450'; cantidad=20; unidadBase='PZA' }) }
    $rutaBorrador = "$uri/api/demo/almacen/borradores/$uidBorrador"
    Add-Type -AssemblyName System.Net.Http
    $clienteBorradorAjeno = [System.Net.Http.HttpClient]::new()
    $contenidoBorradorAjeno = [System.Net.Http.StringContent]::new(($datosBorrador | ConvertTo-Json -Depth 5),
        [System.Text.Encoding]::UTF8, 'application/json')
    try {
        $clienteBorradorAjeno.DefaultRequestHeaders.Add('X-Servicio-Simulado', 'quirofano')
        $respuestaBorradorAjeno = $clienteBorradorAjeno.PutAsync($rutaBorrador, $contenidoBorradorAjeno).GetAwaiter().GetResult()
        try { if ([int]$respuestaBorradorAjeno.StatusCode -ne 401) { throw 'Un módulo ajeno pudo editar el borrador.' } }
        finally { $respuestaBorradorAjeno.Dispose() }
    } finally { $contenidoBorradorAjeno.Dispose(); $clienteBorradorAjeno.Dispose() }
    $acuseBorrador = Invoke-RestMethod $rutaBorrador -Method Put -ContentType 'application/json' `
        -Headers @{ 'X-Servicio-Simulado' = 'banco-sangre' } -Body ($datosBorrador | ConvertTo-Json -Depth 5)
    if ($acuseBorrador.borradorId -ne $uidBorrador -or $acuseBorrador.estado -ne 'borrador') {
        throw 'El borrador no devolvió el identificador esperado.'
    }
    $datosBorrador.partidas[0].cantidad = 21
    Invoke-RestMethod $rutaBorrador -Method Put -ContentType 'application/json' `
        -Headers @{ 'X-Servicio-Simulado' = 'banco-sangre' } -Body ($datosBorrador | ConvertTo-Json -Depth 5) | Out-Null
    EjecutarEnSql $basePrueba @"
IF NOT EXISTS (SELECT 1 FROM wh.WarehouseRequisition r JOIN wh.WarehouseRequisitionLine l
    ON l.WarehouseRequisitionId=r.WarehouseRequisitionId
    WHERE r.DraftUid='$uidBorrador' AND r.Status='DRAFT' AND l.Quantity=21
        AND JSON_VALUE(r.PayloadJson,'$.partidas[0].cantidad')='21')
    THROW 51948, 'El borrador actualizado no coincide con la petición guardada.', 1;
PRINT 'Verificado: alta y edición del borrador por HTTP.';
"@
    $equipoConservacion = [guid]::NewGuid().ToString()
    $unidadConservacion = [guid]::NewGuid().ToString()
    $incidenciaConservacion = [guid]::NewGuid().ToString()
    EjecutarEnSql $basePrueba @"
DECLARE @ubicacion int = (SELECT StorageLocationId FROM inv.StorageLocation WHERE LocationCode='CHECK-SUM');
INSERT inv.RefrigerationEquipment (EquipmentUid, EquipmentCode, DisplayName, EquipmentType, StorageLocationId, OperationalStatus)
VALUES ('$equipoConservacion', 'CHECK-INCIDENT', N'Equipo ficticio', 'REFRIGERATOR', @ubicacion, 'OPERATIONAL');
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    ABOGroup, RhD, BloodGroupVerifiedAtUtc, CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
SELECT '$unidadConservacion', 'CHECK-INCIDENT', 'ERITROCITOS', 'CHECK-SUM', PreservationPolicyId,
    'O','POS',SYSUTCDATETIME(), DATEADD(day,-1,SYSUTCDATETIME()), DATEADD(day,1,SYSUTCDATETIME()), 'AVAILABLE', @ubicacion, NEWID()
FROM cat.PreservationPolicy WHERE ProductVariantCode='CHECK-SUM';
IF NOT EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid='$unidadConservacion')
    THROW 51939, 'La unidad ficticia debe estar disponible antes de la incidencia.', 1;
"@
    $incidencia = @{ uid=$incidenciaConservacion; equipoUid=$equipoConservacion; tipo='POWER_FAILURE';
        descripcion='Incidencia de prueba'; unidades=@($unidadConservacion) }
    Enviar 'inventario/incidencias-conservacion' $incidencia 401 'urgencias' | Out-Null
    Enviar 'inventario/incidencias-conservacion' $incidencia 200 | Out-Null
    Enviar 'inventario/incidencias-conservacion' $incidencia 200 | Out-Null
    $incidencia.descripcion = 'incidencia de prueba'
    Enviar 'inventario/incidencias-conservacion' $incidencia 409 | Out-Null
    $observacion = @{ operacionUid=[Guid]::NewGuid(); estadoRespaldo='ACTIVE'; equipoRecuperado=$true; notas='Prueba ficticia' }
    $rutaContingencia = "inventario/incidencias-conservacion/$incidenciaConservacion/contingencia"
    Enviar $rutaContingencia @{ operacionUid=[Guid]::NewGuid(); estadoRespaldo='ACTIVE'; notas='Falta recuperación' } 400 | Out-Null
    Enviar $rutaContingencia $observacion 200 | Out-Null
    Enviar $rutaContingencia $observacion 200 | Out-Null
    $observacion.estadoRespaldo = 'FAILED'
    Enviar $rutaContingencia $observacion 409 | Out-Null
    $detalleIncidencia = Invoke-RestMethod "$uri/api/demo/inventario/incidencias-conservacion/$incidenciaConservacion" `
        -Headers @{ 'X-Servicio-Simulado' = 'banco-sangre' }
    if ($detalleIncidencia.uid -ne $incidenciaConservacion -or $detalleIncidencia.equipoUid -ne $equipoConservacion `
        -or @($detalleIncidencia.unidades).Count -ne 1 -or -not $detalleIncidencia.unidades[0].bloqueoActivo `
        -or $detalleIncidencia.unidades[0].unidadUid -ne $unidadConservacion `
        -or @($detalleIncidencia.observaciones).Count -ne 1 -or $detalleIncidencia.observaciones[0].estadoRespaldo -ne 'ACTIVE') {
        throw 'La consulta no refleja las unidades u observaciones de la incidencia.'
    }
    $clienteConsulta = [System.Net.Http.HttpClient]::new()
    try {
        $clienteConsulta.DefaultRequestHeaders.Add('X-Servicio-Simulado', 'urgencias')
        $respuestaConsulta = $clienteConsulta.GetAsync("$uri/api/demo/inventario/incidencias-conservacion/$incidenciaConservacion").GetAwaiter().GetResult()
        try { if ([int]$respuestaConsulta.StatusCode -ne 401) { throw 'Un módulo ajeno consultó la incidencia.' } }
        finally { $respuestaConsulta.Dispose() }
    } finally { $clienteConsulta.Dispose() }
    EjecutarEnSql $basePrueba @"
IF (SELECT COUNT(*) FROM inv.UnitBlock b JOIN inv.BloodUnit u ON u.BloodUnitId=b.BloodUnitId
    WHERE u.UnitUid='$unidadConservacion' AND b.ReleasedAtUtc IS NULL) <> 1
    OR (SELECT COUNT(*) FROM inv.ConservationIncident WHERE IncidentUid='$incidenciaConservacion') <> 1
    OR (SELECT COUNT(*) FROM inv.PowerContingencyObservation o JOIN inv.ConservationIncident i
        ON i.ConservationIncidentId=o.ConservationIncidentId WHERE i.IncidentUid='$incidenciaConservacion'
            AND o.BackupStatus='ACTIVE' AND o.EquipmentRecovered=1) <> 1
    OR EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid='$unidadConservacion')
    THROW 51940, 'La incidencia no quedó en revisión o la unidad sigue disponible.', 1;
PRINT 'Verificado: incidencia idempotente y unidad bloqueada.';
"@
    $inicioPeriodo = [DateTimeOffset]::UtcNow.AddMinutes(-1).ToString('o')
    $desde = [Uri]::EscapeDataString($inicioPeriodo)
    $hasta = [Uri]::EscapeDataString([DateTimeOffset]::UtcNow.AddHours(1).ToString('o'))
    $rutaEstadisticas = "$uri/api/demo/donadores/estadisticas?desde=$desde&hasta=$hasta"
    $estadisticasIniciales = Invoke-RestMethod $rutaEstadisticas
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
    $estadisticas = Invoke-RestMethod $rutaEstadisticas
    if (($estadisticas.donadoresUnicos - $estadisticasIniciales.donadoresUnicos) -ne 1 -or
        ($estadisticas.evaluaciones - $estadisticasIniciales.evaluaciones) -ne 2 -or
        ($estadisticas.donaciones - $estadisticasIniciales.donaciones) -ne 1) {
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
            componente = 'ERITROCITOS'; prioridad = 'URGENTE'; cantidad = 1 } 201 'urgencias'
    )
    $cola = Invoke-RestMethod "$uri/api/demo/solicitudes/pendientes" -Headers @{ 'X-Servicio-Simulado' = 'banco-sangre' }
    $ordenadas = @($cola | Where-Object { $_.folio -eq $solicitudes[0].folio -or $_.folio -eq $solicitudes[1].folio })
    if ($ordenadas.Count -ne 2 -or $ordenadas[0].folio -ne $solicitudes[1].folio -or $ordenadas[1].folio -ne $solicitudes[0].folio) {
        throw 'La cola no da prioridad a la solicitud urgente.'
    }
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
    # Espera un ciclo de lectura sin mutaciones para que el primer aviso represente
    # la revisión actual, no una operación anterior a esta prueba.
    Start-Sleep -Seconds 6
    $origenNoAutorizado = [System.Net.WebSockets.ClientWebSocket]::new()
    $limiteOrigen = [System.Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(10))
    try {
        $origenNoAutorizado.Options.SetRequestHeader('Origin', 'http://origen-no-autorizado.test')
        $aceptado = $false
        try {
            $origenNoAutorizado.ConnectAsync([Uri]"ws://127.0.0.1:$numeroPuertoAvisos/ws/inventario", $limiteOrigen.Token).GetAwaiter().GetResult() | Out-Null
            $aceptado = $true
        } catch [System.Net.WebSockets.WebSocketException] { }
        if ($aceptado) { throw 'El servicio aceptó un origen web no autorizado.' }
    } finally {
        $origenNoAutorizado.Dispose()
        $limiteOrigen.Dispose()
    }
    $socket = [System.Net.WebSockets.ClientWebSocket]::new()
    $plazoSocket = [System.Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(30))
    try {
        $socket.Options.SetRequestHeader('Origin', 'http://localhost:4200')
        $socket.ConnectAsync([Uri]"ws://127.0.0.1:$numeroPuertoAvisos/ws/inventario", $plazoSocket.Token).GetAwaiter().GetResult() | Out-Null
        function RecibirAviso($conexion, $cancelacion) {
            $datos = [byte[]]::new(256)
            $fragmento = [ArraySegment[byte]]::new($datos)
            $recibido = $conexion.ReceiveAsync($fragmento, $cancelacion).GetAwaiter().GetResult()
            if ($recibido.MessageType -ne [System.Net.WebSockets.WebSocketMessageType]::Text -or -not $recibido.EndOfMessage) {
                throw 'El servicio devolvió un aviso inesperado.'
            }
            $mensaje = [Text.Encoding]::UTF8.GetString($datos, 0, $recibido.Count)
            if ($mensaje -cne '{"tipo":"inventario.actualizado"}') { throw 'El contenido del aviso no coincide.' }
        }
        RecibirAviso $socket $plazoSocket.Token
        $bloqueo = Enviar "$rutaUnidad/bloqueos" @{ codigo = 'PRUEBA'; motivo = 'Bloqueo de verificación' } 200
        RecibirAviso $socket $plazoSocket.Token
        'Verificados: origen WebSocket restringido y aviso tras un cambio confirmado, sin datos clínicos.'
    } finally {
        $socket.Dispose()
        $plazoSocket.Dispose()
    }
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
    $pendiente = Enviar 'solicitudes' @{ uidSolicitudOrigen = [Guid]::NewGuid(); uidPaciente = [Guid]::NewGuid()
        componente = 'ERITROCITOS'; prioridad = 'NORMAL'; cantidad = 4 } 201 'quirofano'
    $uidDemanda = [Guid]::ParseExact($pendiente.folio.Substring(4), 'N')
    EjecutarSql "UPDATE req.HospitalRequest SET ReceivedAtUtc='2001-01-15T12:00:00' WHERE RequestUid='$uidDemanda';"
    $rutaDemanda = "$uri/api/demo/inventario/demanda?desde=2001-01-01T00:00:00Z&hasta=2001-02-01T00:00:00Z"
    $demanda = @(Invoke-RestMethod $rutaDemanda -Headers @{ 'X-Servicio-Simulado' = 'banco-sangre' })
    if ($demanda.Count -ne 1 -or $demanda[0].solicitadas -ne 4 -or $demanda[0].entregadas -ne 0 -or $demanda[0].pendientes -ne 4) {
        throw 'La demanda de la solicitud pendiente es incorrecta.'
    }
    $datosCancelacion = @{ uidCancelacionOrigen = [Guid]::NewGuid(); motivo = 'Cancelación de prueba' }
    $rutaCancelacion = "solicitudes/$($pendiente.folio)/cancelacion"
    Enviar $rutaCancelacion $datosCancelacion 404 'urgencias' | Out-Null
    $cancelada = Enviar $rutaCancelacion $datosCancelacion 200 'quirofano'
    $demandaCancelada = @(Invoke-RestMethod $rutaDemanda -Headers @{ 'X-Servicio-Simulado' = 'banco-sangre' })
    if ($demandaCancelada[0].solicitadas -ne 4 -or $demandaCancelada[0].pendientes -ne 0) {
        throw 'La demanda no refleja la cancelación del saldo.'
    }
    if ($cancelada.estado -ne 'cancelada' -or $cancelada.canceladas -ne 4 -or $cancelada.pendientesDeEntrega -ne 0) {
        throw 'El saldo cancelado es incorrecto.'
    }
    $repetida = Enviar $rutaCancelacion $datosCancelacion 200 'quirofano'
    if ($repetida.folio -ne $cancelada.folio -or $repetida.canceladas -ne 4) { throw 'La cancelación no es idempotente.' }
    Enviar $rutaCancelacion @{ uidCancelacionOrigen = $datosCancelacion.uidCancelacionOrigen; motivo = 'Otro motivo' } 409 'quirofano' | Out-Null
    Enviar $rutaCancelacion @{ uidCancelacionOrigen = [Guid]::NewGuid(); motivo = 'Repetida' } 409 'quirofano' | Out-Null
    'Verificados: cancelación, propiedad del folio, saldo, reintento y conflicto de datos.'
    $unidadDevuelta = [Guid]::NewGuid()
    $origenSolicitud = [Guid]::NewGuid()
    $origenEntrega = [Guid]::NewGuid()
    $muestraEntrega = [Guid]::NewGuid()
    EjecutarSql @"
SET NOCOUNT ON;
DECLARE @actor uniqueidentifier = NEWID(), @solicitud uniqueidentifier, @lista nvarchar(max) = N'["$unidadDevuelta"]';
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    ABOGroup, RhD, BloodGroupVerifiedAtUtc, CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
SELECT '$unidadDevuelta','CHECK-RETURN-HTTP','ERITROCITOS','CHECK-SUM', PreservationPolicyId, 'O','POS', SYSUTCDATETIME(),
    DATEADD(day,-1,SYSUTCDATETIME()),DATEADD(day,1,SYSUTCDATETIME()),'AVAILABLE',
    (SELECT StorageLocationId FROM inv.StorageLocation WHERE LocationCode='CHECK-SUM'), @actor
FROM cat.PreservationPolicy WHERE ProductVariantCode='CHECK-SUM';
DECLARE @paciente uniqueidentifier = NEWID();
EXEC req.RegisterSupplyRequest 'QUIROFANO', '$origenSolicitud', @paciente, NULL, 'ERITROCITOS', 1, 'URGENTE', NULL, 0x01, @actor;
SELECT @solicitud = RequestUid FROM req.HospitalRequest WHERE SourceRequestUid='$origenSolicitud';
INSERT don.Sample (SampleUid, HospitalRequestId, SampleTypeCode, CollectedAtUtc, Status)
SELECT '$muestraEntrega', HospitalRequestId, 'DEMO', SYSUTCDATETIME(), 'COLLECTED' FROM req.HospitalRequest WHERE RequestUid=@solicitud;
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @lista, @actor, '$muestraEntrega', 1;
EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor;
EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion='$origenEntrega';
"@
    $folioDeEntrega = (EjecutarSql "SET NOCOUNT ON; SELECT LOWER(REPLACE(CONVERT(varchar(36),DeliveryUid),'-','')) FROM req.Delivery WHERE SourceDeliveryUid='$origenEntrega';" | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^[0-9a-f]{32}$' } | Select-Object -First 1)
    if (-not $folioDeEntrega) { throw 'No se obtuvo el folio de la entrega de prueba.' }
    $rutaRecepcionEntrega = "entregas/ENT-$folioDeEntrega/unidades/$unidadDevuelta/recepcion"
    $datosAcuse = @{ idOperacionOrigen = [Guid]::NewGuid(); resultado = 'DAMAGED'; notas = 'Daño ficticio' }
    Enviar $rutaRecepcionEntrega $datosAcuse 404 'urgencias' | Out-Null
    Enviar $rutaRecepcionEntrega @{ idOperacionOrigen = [Guid]::NewGuid(); resultado = 'MISSING' } 400 'quirofano' | Out-Null
    $acuse = Enviar $rutaRecepcionEntrega $datosAcuse 201 'quirofano'
    $acuseRepetido = Enviar $rutaRecepcionEntrega $datosAcuse 200 'quirofano'
    if (-not $acuse.recepcionUid -or $acuse.recepcionUid -ne $acuseRepetido.recepcionUid) {
        throw 'El reintento perdió el acuse de recepción.'
    }
    Enviar $rutaRecepcionEntrega @{ idOperacionOrigen = $datosAcuse.idOperacionOrigen; resultado = 'RECEIVED' } 409 'quirofano' | Out-Null
    EjecutarSql "IF NOT EXISTS (SELECT 1 FROM req.Delivery WHERE SourceDeliveryUid='$origenEntrega' AND Status='PARTIAL_RECEIPT') THROW 51955,'La diferencia de recepción no quedó registrada',1;"
    $rutaDevolucion = "entregas/ENT-$folioDeEntrega/unidades/$unidadDevuelta/devoluciones"
    $datosDevolucion = @{ idOperacionOrigen = [Guid]::NewGuid(); motivo = 'Devolución ficticia' }
    Enviar $rutaDevolucion $datosDevolucion 404 'urgencias' | Out-Null
    $solicitada = Enviar $rutaDevolucion $datosDevolucion 201 'quirofano'
    $solicitadaOtraVez = Enviar $rutaDevolucion $datosDevolucion 200 'quirofano'
    if ($solicitada.idRegistro -ne $solicitadaOtraVez.idRegistro) { throw 'El reintento no conservó el acuse de devolución.' }
    Enviar $rutaDevolucion @{ idOperacionOrigen = $datosDevolucion.idOperacionOrigen; motivo = 'Otro motivo' } 409 'quirofano' | Out-Null
    $datosRecepcion = @{ idOperacion = [Guid]::NewGuid(); condicion = 'Condición ficticia' }
    Enviar "devoluciones/$($solicitada.idRegistro)/recepcion" $datosRecepcion 401 'quirofano' | Out-Null
    Enviar "devoluciones/$($solicitada.idRegistro)/recepcion" $datosRecepcion 201 | Out-Null
    Enviar "devoluciones/$($solicitada.idRegistro)/recepcion" $datosRecepcion 200 | Out-Null
    EjecutarSql "IF EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid='$unidadDevuelta') THROW 51927,'Devolución disponible antes de liberar',1;"
    function ObtenerHoraSqlUtc {
        $hora = EjecutarSql "SET NOCOUNT ON; SELECT CONVERT(varchar(33), CONVERT(datetime2(3), SYSUTCDATETIME()), 126) + 'Z';" |
            ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,3})?Z$' } |
            Select-Object -First 1
        if (-not $hora) { throw 'No se pudo consultar la hora UTC de SQL Server.' }
        return $hora
    }
    $destinoEnDevolucion = @{ idOperacionOrigen = [Guid]::NewGuid(); destino = 'TRANSFUNDIDA'; informadoEn = (ObtenerHoraSqlUtc) }
    Enviar "entregas/ENT-$folioDeEntrega/unidades/$unidadDevuelta/destinos" $destinoEnDevolucion 409 'quirofano' | Out-Null
    $rutaDetalleDevolucion = "$uri/api/demo/devoluciones/$($solicitada.idRegistro)"
    $detalleDevolucion = Invoke-RestMethod $rutaDetalleDevolucion -Headers @{ 'X-Servicio-Simulado' = 'banco-sangre' }
    if ($detalleDevolucion.estado -ne 'recibida_en_revision' -or [string]$detalleDevolucion.unidadUid -ne [string]$unidadDevuelta -or
        $detalleDevolucion.folioEntrega -ne "ENT-$folioDeEntrega" -or $detalleDevolucion.condicionObservada -ne $datosRecepcion.condicion -or
        -not $detalleDevolucion.recibidaPorUid -or -not $detalleDevolucion.recibidaEn -or $detalleDevolucion.resueltaEn) {
        throw 'El detalle de devolución no conserva la trazabilidad de la recepción en revisión.'
    }
    $clienteAjeno = [System.Net.Http.HttpClient]::new()
    try {
        $clienteAjeno.DefaultRequestHeaders.Add('X-Servicio-Simulado', 'quirofano')
        $detalleAjeno = $clienteAjeno.GetAsync($rutaDetalleDevolucion).GetAwaiter().GetResult()
        try { if ([int]$detalleAjeno.StatusCode -ne 401) { throw 'El módulo receptor accedió al detalle interno de la devolución.' } }
        finally { $detalleAjeno.Dispose() }
    } finally { $clienteAjeno.Dispose() }
    'Verificados: recepción en revisión de devolución, trazabilidad, pertenencia, reintentos y exclusión de disponibilidad.'
    $unidadUsada = [Guid]::NewGuid()
    $origenSolicitudUso = [Guid]::NewGuid()
    $origenEntregaUso = [Guid]::NewGuid()
    $muestraUso = [Guid]::NewGuid()
    EjecutarSql @"
SET NOCOUNT ON;
DECLARE @actor uniqueidentifier = NEWID(), @solicitud uniqueidentifier, @paciente uniqueidentifier = NEWID(),
    @lista nvarchar(max) = N'["$unidadUsada"]';
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    ABOGroup, RhD, BloodGroupVerifiedAtUtc, CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
SELECT '$unidadUsada','CHECK-TRANSFUSION','ERITROCITOS','CHECK-SUM', PreservationPolicyId, 'O','POS', SYSUTCDATETIME(),
    DATEADD(day,-1,SYSUTCDATETIME()),DATEADD(day,1,SYSUTCDATETIME()),'AVAILABLE',
    (SELECT StorageLocationId FROM inv.StorageLocation WHERE LocationCode='CHECK-SUM'), @actor
FROM cat.PreservationPolicy WHERE ProductVariantCode='CHECK-SUM';
EXEC req.RegisterSupplyRequest 'QUIROFANO', '$origenSolicitudUso', @paciente, NULL, 'ERITROCITOS', 1, 'NORMAL', NULL, 0x01, @actor;
SELECT @solicitud = RequestUid FROM req.HospitalRequest WHERE SourceRequestUid='$origenSolicitudUso';
INSERT don.Sample (SampleUid, HospitalRequestId, SampleTypeCode, CollectedAtUtc, Status)
SELECT '$muestraUso', HospitalRequestId, 'DEMO', SYSUTCDATETIME(), 'COLLECTED' FROM req.HospitalRequest WHERE RequestUid=@solicitud;
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @lista, @actor, '$muestraUso', 1;
EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor;
EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion='$origenEntregaUso';
"@
    $folioUso = (EjecutarSql "SET NOCOUNT ON; SELECT LOWER(REPLACE(CONVERT(varchar(36),DeliveryUid),'-','')) FROM req.Delivery WHERE SourceDeliveryUid='$origenEntregaUso';" | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^[0-9a-f]{32}$' } | Select-Object -First 1)
    if (-not $folioUso) { throw 'No se obtuvo el folio de la entrega para la prueba de destino.' }
    Enviar "entregas/ENT-$folioUso/unidades/$unidadUsada/recepcion" @{
        idOperacionOrigen = [Guid]::NewGuid(); resultado = 'RECEIVED'
    } 201 'quirofano' | Out-Null
    EjecutarSql "IF NOT EXISTS (SELECT 1 FROM req.Delivery WHERE SourceDeliveryUid='$origenEntregaUso' AND Status='RECEIVED') THROW 51956,'No se confirmó la entrega completa',1;"
    $rutaDestino = "entregas/ENT-$folioUso/unidades/$unidadUsada/destinos"
    foreach ($fechaInvalida in ([DateTimeOffset]::UtcNow.AddDays(-1)), ([DateTimeOffset]::UtcNow.AddDays(1))) {
        Enviar $rutaDestino @{
            idOperacionOrigen = [Guid]::NewGuid(); destino = 'TRANSFUNDIDA'; informadoEn = $fechaInvalida.ToString('o')
        } 400 'quirofano' | Out-Null
    }
    $datosDestino = @{ idOperacionOrigen = [Guid]::NewGuid(); destino = 'TRANSFUNDIDA'; informadoEn = (ObtenerHoraSqlUtc) }
    Enviar $rutaDestino $datosDestino 404 'urgencias' | Out-Null
    $uso = Enviar $rutaDestino $datosDestino 201 'quirofano'
    $usoRepetido = Enviar $rutaDestino $datosDestino 200 'quirofano'
    if ($uso.idRegistro -ne $usoRepetido.idRegistro) { throw 'El reintento del destino cambió el acuse.' }
    Enviar $rutaDestino @{ idOperacionOrigen = $datosDestino.idOperacionOrigen; destino = 'TRANSFUNDIDA'; informadoEn = [DateTimeOffset]::UtcNow.AddDays(-1).ToString('o') } 409 'quirofano' | Out-Null
    Enviar "entregas/ENT-$folioUso/unidades/$unidadUsada/devoluciones" @{ idOperacionOrigen = [Guid]::NewGuid(); motivo = 'Prueba' } 409 'quirofano' | Out-Null
    'Verificados: destino TRANSFUNDIDA, pertenencia, reintentos y rechazo de devolución posterior.'
    $solicitudUso = (EjecutarSql "SET NOCOUNT ON; SELECT LOWER(REPLACE(CONVERT(varchar(36),RequestUid),'-','')) FROM req.HospitalRequest WHERE SourceRequestUid='$origenSolicitudUso';" | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^[0-9a-f]{32}$' } | Select-Object -First 1)
    if (-not $solicitudUso) { throw 'No se encontró la solicitud de prueba.' }
    $reporteEntrega = @{ origenUid=[Guid]::NewGuid(); tipo='POSIBLE_EVENTO_ADVERSO'; descripcion='Evento ficticio';
        folioEntrega="ENT-$folioUso"; folioSolicitud="SOL-$solicitudUso"; unidades=@($unidadUsada) }
    Enviar $rutaReportes $reporteEntrega 404 'urgencias' | Out-Null
    $reporteUnidadAjena = $reporteEntrega.Clone()
    $reporteUnidadAjena.unidades = @($unidadDevuelta)
    Enviar $rutaReportes $reporteUnidadAjena 409 'quirofano' | Out-Null
    $reporteGuardado = Enviar $rutaReportes $reporteEntrega 201 'quirofano'
    $reporteDuplicado = Enviar $rutaReportes $reporteEntrega 200 'quirofano'
    if (-not $reporteGuardado.uid -or $reporteGuardado.uid -ne $reporteDuplicado.uid) {
        throw 'El reintento por entrega no conservó el acuse de hemovigilancia.'
    }
    EjecutarSql @"
IF NOT EXISTS (SELECT 1 FROM req.HemovigilanceReport h JOIN req.Delivery d ON d.DeliveryId=h.DeliveryId
    JOIN req.HemovigilanceReportUnit hu ON hu.HemovigilanceReportId=h.HemovigilanceReportId
    JOIN inv.BloodUnit u ON u.BloodUnitId=hu.BloodUnitId
    WHERE h.ReportUid='$($reporteGuardado.uid)' AND h.ReportedByUid='$env:Persistencia__OperadorDemoUid'
      AND d.SourceDeliveryUid='$origenEntregaUso' AND h.HospitalRequestId=d.HospitalRequestId
      AND h.SourceModuleCode='QUIROFANO' AND u.UnitUid='$unidadUsada')
    THROW 51971,'No se conservó la trazabilidad de hemovigilancia',1;
"@
    'Verificado: hemovigilancia por entrega, rechazo de referencias ajenas y acuse idempotente.'
    $rutaSolicitudUso = "$uri/api/demo/solicitudes/SOL-$solicitudUso"
    $consultaSolicitudUso = Invoke-RestMethod $rutaSolicitudUso -Headers @{ 'X-Servicio-Simulado' = 'quirofano' }
    if ($consultaSolicitudUso.entregas.Count -ne 1 -or $consultaSolicitudUso.entregas[0].folioEntrega -ne "ENT-$folioUso" -or
        [string]$consultaSolicitudUso.entregas[0].unidades[0] -ne [string]$unidadUsada -or $consultaSolicitudUso.pendientesDeEntrega -ne 0) {
        throw 'La consulta por folio no presentó el saldo y las referencias de entrega.'
    }
    $rutaEntregas = "$rutaSolicitudUso/entregas"
    $respuestaEntregas = Invoke-RestMethod $rutaEntregas -Headers @{ 'X-Servicio-Simulado' = 'quirofano' }
    $entregasConsulta = @($respuestaEntregas | ForEach-Object { $_ })
    if ($entregasConsulta.Count -ne 1 -or $entregasConsulta[0].folioEntrega -ne "ENT-$folioUso" -or
        [string]$entregasConsulta[0].unidades[0] -ne [string]$unidadUsada) {
        throw 'La consulta de entregas no devolvió el folio y la unidad correspondientes.'
    }
    $consultaAjena = [System.Net.Http.HttpClient]::new()
    try {
        $consultaAjena.DefaultRequestHeaders.Add('X-Servicio-Simulado', 'urgencias')
        $respuestaAjena = $consultaAjena.GetAsync($rutaEntregas).GetAwaiter().GetResult()
        try { if ([int]$respuestaAjena.StatusCode -ne 404) { throw "La consulta ajena devolvió $([int]$respuestaAjena.StatusCode), no 404." } }
        finally { $respuestaAjena.Dispose() }
    } finally { $consultaAjena.Dispose() }
    'Verificados: consulta de folio y unidades de entrega y aislamiento por módulo simulado.'
    $desdeConsumo = [Uri]::EscapeDataString($inicioPeriodo)
    $hastaConsumo = [Uri]::EscapeDataString([DateTimeOffset]::UtcNow.AddMinutes(1).ToString('o'))
    $resumen = Invoke-RestMethod "$uri/api/demo/consumo?desde=$desdeConsumo&hasta=$hastaConsumo" -Headers @{ 'X-Servicio-Simulado' = 'banco-sangre' }
    $consumoQuirofano = @($resumen | Where-Object { $_.modulo -eq 'QUIROFANO' })
    if ($consumoQuirofano.Count -ne 1 -or $consumoQuirofano[0].entregadas -ne 2 -or
        $consumoQuirofano[0].devueltasRecibidas -ne 1 -or $consumoQuirofano[0].transfundidas -ne 1) {
        throw 'El consumo por módulo no distingue las entregas, devoluciones recibidas y transfusiones.'
    }
    'Verificados: conteos separados de entregas, devoluciones recibidas y consumo confirmado.'
    $unidadCarrera = [Guid]::NewGuid()
    $solicitudCarrera = [Guid]::NewGuid()
    $entregaCarrera = [Guid]::NewGuid()
    $muestraCarrera = [Guid]::NewGuid()
    EjecutarSql @"
SET NOCOUNT ON;
DECLARE @actor uniqueidentifier = NEWID(), @paciente uniqueidentifier = NEWID(), @solicitud uniqueidentifier,
    @lista nvarchar(max) = N'["$unidadCarrera"]';
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    ABOGroup, RhD, BloodGroupVerifiedAtUtc, CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
SELECT '$unidadCarrera','CHECK-CARRERA-DESTINO','ERITROCITOS','CHECK-SUM',PreservationPolicyId,'O','POS',SYSUTCDATETIME(),
    DATEADD(day,-1,SYSUTCDATETIME()),DATEADD(day,1,SYSUTCDATETIME()),'AVAILABLE',
    (SELECT StorageLocationId FROM inv.StorageLocation WHERE LocationCode='CHECK-SUM'),@actor
FROM cat.PreservationPolicy WHERE ProductVariantCode='CHECK-SUM';
EXEC req.RegisterSupplyRequest 'QUIROFANO', '$solicitudCarrera', @paciente, NULL, 'ERITROCITOS', 1, 'NORMAL', NULL, 0x01, @actor;
SELECT @solicitud=RequestUid FROM req.HospitalRequest WHERE SourceRequestUid='$solicitudCarrera';
INSERT don.Sample (SampleUid, HospitalRequestId, SampleTypeCode, CollectedAtUtc, Status)
SELECT '$muestraCarrera',HospitalRequestId,'DEMO',SYSUTCDATETIME(),'COLLECTED' FROM req.HospitalRequest WHERE RequestUid=@solicitud;
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @lista, @actor, '$muestraCarrera', 1;
EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor;
EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion='$entregaCarrera';
"@
    $folioCarrera = (EjecutarSql "SET NOCOUNT ON; SELECT LOWER(REPLACE(CONVERT(varchar(36),DeliveryUid),'-','')) FROM req.Delivery WHERE SourceDeliveryUid='$entregaCarrera';" | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^[0-9a-f]{32}$' } | Select-Object -First 1)
    if (-not $folioCarrera) { throw 'No se encontró el folio para la prueba concurrente.' }
    $httpCarrera = [System.Net.Http.HttpClient]::new()
    $httpCarrera.Timeout = [TimeSpan]::FromSeconds(20)
    $httpCarrera.DefaultRequestHeaders.Add('X-Servicio-Simulado', 'quirofano')
    $jsonDevolucion = @{ idOperacionOrigen = [Guid]::NewGuid(); motivo = 'Carrera ficticia' } | ConvertTo-Json -Compress
    $jsonDestino = @{ idOperacionOrigen = [Guid]::NewGuid(); destino = 'TRANSFUNDIDA'; informadoEn = (ObtenerHoraSqlUtc) } | ConvertTo-Json -Compress
    $contenidoDevolucion = [System.Net.Http.StringContent]::new($jsonDevolucion, [Text.Encoding]::UTF8, 'application/json')
    $contenidoDestino = [System.Net.Http.StringContent]::new($jsonDestino, [Text.Encoding]::UTF8, 'application/json')
    try {
        $raizCarrera = "$uri/api/demo/entregas/ENT-$folioCarrera/unidades/$unidadCarrera"
        $tareasCarrera = @($httpCarrera.PostAsync("$raizCarrera/devoluciones", $contenidoDevolucion),
            $httpCarrera.PostAsync("$raizCarrera/destinos", $contenidoDestino))
        $respuestasCarrera = @($tareasCarrera | ForEach-Object { $_.GetAwaiter().GetResult() })
        try {
            $codigosCarrera = @($respuestasCarrera | ForEach-Object { [int]$_.StatusCode } | Sort-Object)
            if (($codigosCarrera -join ',') -ne '201,409') { throw "Resultado concurrente inesperado: $codigosCarrera" }
        } finally { $respuestasCarrera | ForEach-Object { $_.Dispose() } }
    } finally {
        $contenidoDevolucion.Dispose()
        $contenidoDestino.Dispose()
        $httpCarrera.Dispose()
    }
    EjecutarSql @"
IF (SELECT COUNT(*) FROM req.ReturnRequest rr JOIN req.DeliveryUnit du ON du.DeliveryUnitId=rr.DeliveryUnitId
    JOIN inv.BloodUnit u ON u.BloodUnitId=du.BloodUnitId WHERE u.UnitUid='$unidadCarrera')
 + (SELECT COUNT(*) FROM req.UnitOutcome o JOIN req.DeliveryUnit du ON du.DeliveryUnitId=o.DeliveryUnitId
    JOIN inv.BloodUnit u ON u.BloodUnitId=du.BloodUnitId WHERE u.UnitUid='$unidadCarrera' AND o.OutcomeCode='TRANSFUSED') <> 1
    THROW 51930, 'Una unidad no puede devolverse y transfundirse al mismo tiempo.', 1;
"@
    'Verificada: una devolución y una transfusión simultáneas no se aceptan para la misma unidad.'

    $uuids = @(1..3 | ForEach-Object { [Guid]::NewGuid() })
    $unidadReincorporada, $unidadBaja, $unidadRechazada = $uuids
    $origenUrgencia = [Guid]::NewGuid()
    $urgencia = Enviar 'solicitudes' @{
        uidSolicitudOrigen=$origenUrgencia; uidPaciente=[Guid]::NewGuid(); uidTriage=[Guid]::NewGuid()
        componente='ERITROCITOS'; cantidad=3; prioridad='URGENTE'
    } 201 'urgencias'
    $normal = Enviar 'solicitudes' @{
        uidSolicitudOrigen=[Guid]::NewGuid(); uidPaciente=[Guid]::NewGuid(); componente='ERITROCITOS'; cantidad=1; prioridad='NORMAL'
    } 201 'urgencias'
    EjecutarSql @"
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    ABOGroup, RhD, BloodGroupVerifiedAtUtc, CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
SELECT datos.Uid, datos.Numero, 'ERITROCITOS','CHECK-SUM', p.PreservationPolicyId, 'O','POS',SYSUTCDATETIME(),
    DATEADD(day,-1,SYSUTCDATETIME()),DATEADD(day,1,SYSUTCDATETIME()),'AVAILABLE',
    (SELECT StorageLocationId FROM inv.StorageLocation WHERE LocationCode='CHECK-SUM'),NEWID()
FROM cat.PreservationPolicy p CROSS JOIN (VALUES ('$unidadReincorporada','CHECK-F5-RET'),
    ('$unidadBaja','CHECK-F5-BAJA'), ('$unidadRechazada','CHECK-F5-RECH')) datos(Uid, Numero)
WHERE p.ProductVariantCode='CHECK-SUM';
"@
    $datosExcepcion = @{ idOperacion=[Guid]::NewGuid(); motivo='Ejercicio ficticio de urgencia'; unidades=$uuids }
    $rutaExcepcion = "solicitudes/$($urgencia.folio)/liberaciones-anticipadas"
    Enviar "solicitudes/$($normal.folio)/liberaciones-anticipadas" $datosExcepcion 409 'medico-urgencias' | Out-Null
    Enviar $rutaExcepcion $datosExcepcion 401 | Out-Null
    $folioPorCancelar = Enviar 'solicitudes' @{
        uidSolicitudOrigen=[Guid]::NewGuid(); uidPaciente=[Guid]::NewGuid(); uidTriage=[Guid]::NewGuid()
        componente='ERITROCITOS'; cantidad=1; prioridad='URGENTE'
    } 201 'urgencias'
    $liberacionPorCancelar = Enviar "solicitudes/$($folioPorCancelar.folio)/liberaciones-anticipadas" @{
        idOperacion=[Guid]::NewGuid(); motivo='Prueba de cancelación del folio'; unidades=@($unidadBaja)
    } 201 'medico-urgencias'
    Enviar "solicitudes/$($folioPorCancelar.folio)/cancelacion" @{
        uidCancelacionOrigen=[Guid]::NewGuid(); motivo='Ejercicio cancelado'
    } 200 'urgencias' | Out-Null
    Enviar "liberaciones-anticipadas/$($liberacionPorCancelar.uid)/autorizacion" @{} 409 | Out-Null
    $liberacionCancelada = Invoke-RestMethod "$uri/api/demo/liberaciones-anticipadas/$($liberacionPorCancelar.uid)" -Headers $h
    if ($liberacionCancelada.estado -ne 'cancelada' -or $liberacionCancelada.folioEntrega) {
        throw 'El seguimiento debe reflejar la cancelación del folio sin despacho.'
    }
    $pendiente = Enviar $rutaExcepcion $datosExcepcion 201 'medico-urgencias'
    if ($pendiente.estado -ne 'pendiente_autorizacion' -or $pendiente.folioEntrega -or
        [string]$pendiente.solicitadaPorUid -ne $env:Demostracion__MedicoUrgenciasUid) {
        throw 'El registro de urgencia no conservó al solicitante o despachó sin autorización.'
    }
    $datosExcepcionReordenados = $datosExcepcion.Clone()
    $datosExcepcionReordenados.unidades = @($unidadRechazada, $unidadBaja, $unidadReincorporada)
    Enviar $rutaExcepcion $datosExcepcionReordenados 200 'medico-urgencias' | Out-Null
    $datosExcepcionReordenados.motivo = 'Motivo con cambio'
    Enviar $rutaExcepcion $datosExcepcionReordenados 409 'medico-urgencias' | Out-Null
    Enviar "suministro/solicitudes/$($urgencia.folio)/entregas" @{
        uidOperacionOrigen=[Guid]::NewGuid(); unidades=$uuids
    } 409 | Out-Null
    $rutaAutorizacion = "liberaciones-anticipadas/$($pendiente.uid)/autorizacion"
    Enviar $rutaAutorizacion @{} 401 'medico-urgencias' | Out-Null
    EjecutarSql "UPDATE inv.BloodUnit SET Status='PENDING_TESTS' WHERE UnitUid='$unidadBaja';"
    Enviar $rutaAutorizacion @{} 409 | Out-Null
    $saldoAntesDeAutorizar = Invoke-RestMethod "$uri/api/demo/solicitudes/$($urgencia.folio)" -Headers @{ 'X-Servicio-Simulado'='urgencias' }
    if ($saldoAntesDeAutorizar.entregadas -ne 0) { throw 'El rechazo de una unidad provocó un despacho parcial.' }
    EjecutarSql "UPDATE inv.BloodUnit SET Status='AVAILABLE' WHERE UnitUid='$unidadBaja';"
    $emitida = Enviar $rutaAutorizacion @{} 201
    $emitidaOtraVez = Enviar $rutaAutorizacion @{} 200
    $seguimiento = Invoke-RestMethod "$uri/api/demo/liberaciones-anticipadas/$($pendiente.uid)" -Headers $h
    if ($emitida.estado -ne 'despachada' -or $emitida.folioEntrega -ne $emitidaOtraVez.folioEntrega -or
        $seguimiento.folioEntrega -ne $emitida.folioEntrega -or $seguimiento.unidades.Count -ne 3 -or
        [string]$seguimiento.autorizadaPorUid -ne $env:Persistencia__OperadorDemoUid -or
        -not $seguimiento.solicitadaEn -or -not $seguimiento.autorizadaEn -or $seguimiento.versionReglas -ne 'DEMO-F5-1') {
        throw 'La autorización, los responsables o el seguimiento del despacho son incorrectos.'
    }
    $entregaUrgente = Invoke-RestMethod "$uri/api/demo/entregas/$($emitida.folioEntrega)" -Headers @{ 'X-Servicio-Simulado'='urgencias' }
    if ($entregaUrgente.unidades.Count -ne 3) { throw 'El comprobante no concuerda con la excepción autorizada.' }

    foreach ($caso in @(
        @{ unidad=$unidadReincorporada; disposicion='REINCORPORAR'; estado='aceptada' },
        @{ unidad=$unidadBaja; disposicion='BAJA'; estado='baja' },
        @{ unidad=$unidadRechazada; disposicion='RECHAZAR'; estado='rechazada' }
    )) {
        $rutaUnidad = "entregas/$($emitida.folioEntrega)/unidades/$($caso.unidad)"
        $devolucionDemo = Enviar "$rutaUnidad/devoluciones" @{
            idOperacionOrigen=[Guid]::NewGuid(); motivo='Devolución de una unidad ficticia'
        } 201 'urgencias'
        $rutaRecepcionDemo = "devoluciones/$($devolucionDemo.idRegistro)/recepcion"
        $rutaResolucionDemo = "devoluciones/$($devolucionDemo.idRegistro)/resolucion"
        $recepcionDemo = @{ idOperacion=[Guid]::NewGuid(); condicion='Condición observada en simulación' }
        $resolucionDemo = @{ idOperacion=[Guid]::NewGuid(); disposicion=$caso.disposicion; motivo='Decisión de demostración'; evidencia='Registro ficticio de conservación' }
        Enviar $rutaResolucionDemo $resolucionDemo 409 | Out-Null
        Enviar $rutaRecepcionDemo $recepcionDemo 201 | Out-Null
        EjecutarSql "IF EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid='$($caso.unidad)') THROW 51940, 'Unidad en revisión disponible.', 1;"
        Enviar $rutaResolucionDemo $resolucionDemo 401 'urgencias' | Out-Null
        if ($caso.disposicion -eq 'REINCORPORAR') {
            $sinEvidencia = $resolucionDemo.Clone()
            $sinEvidencia.Remove('evidencia')
            Enviar $rutaResolucionDemo $sinEvidencia 400 | Out-Null
        }
        $resuelta = Enviar $rutaResolucionDemo $resolucionDemo 201
        $repetida = Enviar $rutaResolucionDemo $resolucionDemo 200
        if ($resuelta.estado -ne $caso.estado -or $resuelta.resueltaEn -ne $repetida.resueltaEn -or
            [string]$resuelta.resueltaPorUid -ne $env:Persistencia__OperadorDemoUid -or
            $resuelta.motivoResolucion -ne $resolucionDemo.motivo -or $resuelta.evidenciaResolucion -ne $resolucionDemo.evidencia) {
            throw 'La disposición no conservó la trazabilidad o el acuse.'
        }
        $resolucionDemo.motivo = 'Esto no debe sobrescribir la resolución'
        Enviar $rutaResolucionDemo $resolucionDemo 409 | Out-Null
        Enviar $rutaRecepcionDemo $recepcionDemo 200 | Out-Null
        Enviar "$rutaUnidad/devoluciones" @{ idOperacionOrigen=[Guid]::NewGuid(); motivo='Otra devolución' } 409 'urgencias' | Out-Null
        Enviar "$rutaUnidad/destinos" @{
            idOperacionOrigen=[Guid]::NewGuid(); destino='TRANSFUNDIDA'; informadoEn=(ObtenerHoraSqlUtc)
        } 409 'urgencias' | Out-Null
    }
    EjecutarSql @"
IF NOT EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid='$unidadReincorporada')
    OR EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid IN ('$unidadBaja','$unidadRechazada'))
    THROW 51941, 'La existencia no corresponde a las disposiciones registradas.', 1;
IF NOT EXISTS (SELECT 1 FROM inv.BloodUnit WHERE UnitUid='$unidadBaja' AND Status='DISCARDED')
    THROW 51942, 'No se registró la baja de la unidad.', 1;
DECLARE @solicitud uniqueidentifier = '$([Guid]::ParseExact($normal.folio.Substring(4), 'N'))', @muestra uniqueidentifier = NEWID(),
    @lista nvarchar(max) = N'["$unidadReincorporada"]', @actor uniqueidentifier = NEWID(), @operacion uniqueidentifier = NEWID();
INSERT don.Sample (SampleUid, HospitalRequestId, SampleTypeCode, CollectedAtUtc, Status)
SELECT @muestra, HospitalRequestId, 'DEMO', SYSUTCDATETIME(), 'COLLECTED' FROM req.HospitalRequest WHERE RequestUid=@solicitud;
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @lista, @actor, @muestra, 1;
EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor;
EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion=@operacion;
IF (SELECT COUNT(*) FROM req.DeliveryUnit du JOIN inv.BloodUnit u ON u.BloodUnitId=du.BloodUnitId WHERE u.UnitUid='$unidadReincorporada') <> 2
    THROW 51943, 'El nuevo despacho no conservó el historial del previo.', 1;
"@
    $saldoUrgente = Invoke-RestMethod "$uri/api/demo/solicitudes/$($urgencia.folio)" -Headers @{ 'X-Servicio-Simulado'='urgencias' }
    if ($saldoUrgente.entregadas -ne 3 -or $saldoUrgente.pendientesDeEntrega -ne 0) {
        throw 'Las devoluciones alteraron el saldo histórico de la solicitud original.'
    }
    'Verificados: autorización anticipada, seguimiento, idempotencia, tres disposiciones y nuevo despacho con historial.'

    EjecutarSql "INSERT cat.ComponentType (ComponentCode, DisplayName, IsActive) VALUES ('CATALOGO_INACTIVO', N'Componente de prueba', 0);"
    $consultaDisponibilidad = "$uri/api/demo/disponibilidad?componente="
    function CodigoHttpGet([string]$direccion, [string]$modulo) {
        $clienteHttp = [System.Net.Http.HttpClient]::new()
        try {
            $clienteHttp.DefaultRequestHeaders.Add('X-Servicio-Simulado', $modulo)
            $respuestaHttp = $clienteHttp.GetAsync($direccion).GetAwaiter().GetResult()
            try { return [int]$respuestaHttp.StatusCode } finally { $respuestaHttp.Dispose() }
        } finally { $clienteHttp.Dispose() }
    }
    foreach ($componente in @('NO_CATALOGADO', 'CATALOGO_INACTIVO')) {
        $datosSinCatalogo = @{ uidSolicitudOrigen=[Guid]::NewGuid(); uidPaciente=[Guid]::NewGuid()
            componente=$componente; cantidad=1; prioridad='NORMAL' }
        Enviar 'solicitudes' $datosSinCatalogo 400 'quirofano' | Out-Null
        $codigoDisponibilidad = CodigoHttpGet "$consultaDisponibilidad$componente" 'banco-sangre'
        if ($codigoDisponibilidad -ne 400) { throw "Se aceptó en disponibilidad el componente $componente." }
    }
    $sinExistencias = Invoke-RestMethod "${consultaDisponibilidad}CRIOPRECIPITADO" -Headers $h
    if ($sinExistencias.componente -ne 'CRIOPRECIPITADO' -or $sinExistencias.disponibles -ne 0) {
        throw 'Un componente activo sin existencias debe devolver un conteo válido de cero.'
    }

    $quirofanoRevision = @{ 'X-Servicio-Simulado' = 'quirofano' }
    $origenRevision = [Guid]::NewGuid()
    $solicitudRevision = Enviar 'solicitudes' @{
        uidSolicitudOrigen=$origenRevision; uidPaciente=[Guid]::NewGuid()
        componente='ERITROCITOS'; cantidad=1; prioridad='NORMAL'
    } 201 'quirofano'
    $rutaRevision = "$uri/api/demo/solicitudes/$($solicitudRevision.folio)"
    $sinMotivo = Invoke-RestMethod $rutaRevision -Headers $quirofanoRevision
    if ($sinMotivo.PSObject.Properties['motivo']) { throw 'Un folio recién recibido no debe incluir motivo.' }
    EjecutarSql @"
DECLARE @id bigint = (SELECT HospitalRequestId FROM req.HospitalRequest
    WHERE SourceRequestUid='$origenRevision' AND SourceModuleCode='QUIROFANO');
DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
UPDATE req.HospitalRequest SET Status='CORRECTION_REQUIRED' WHERE HospitalRequestId=@id;
INSERT req.RequestStatusHistory (HospitalRequestId, PreviousStatus, NewStatus, ChangedAtUtc, ChangedByUid, Reason)
VALUES (@id, 'RECEIVED', 'CORRECTION_REQUIRED', @ahora, NEWID(), N'Motivo anterior');
INSERT req.RequestStatusHistory (HospitalRequestId, PreviousStatus, NewStatus, ChangedAtUtc, ChangedByUid, Reason)
VALUES (@id, 'CORRECTION_REQUIRED', 'CORRECTION_REQUIRED', @ahora, NEWID(), N'Corrige la referencia de la solicitud ficticia.');
"@
    $requiereCorreccion = Invoke-RestMethod $rutaRevision -Headers $quirofanoRevision
    if ($requiereCorreccion.estado -ne 'requiere_correccion' -or
        $requiereCorreccion.motivo -ne 'Corrige la referencia de la solicitud ficticia.' -or $requiereCorreccion.pendientesDeEntrega -ne 1) {
        throw 'La consulta no devolvió el motivo vigente de corrección.'
    }
    EjecutarSql @"
DECLARE @id bigint = (SELECT HospitalRequestId FROM req.HospitalRequest
    WHERE SourceRequestUid='$origenRevision' AND SourceModuleCode='QUIROFANO');
UPDATE req.HospitalRequest SET Status='REJECTED' WHERE HospitalRequestId=@id;
INSERT req.RequestStatusHistory (HospitalRequestId, PreviousStatus, NewStatus, ChangedAtUtc, ChangedByUid, Reason)
VALUES (@id, 'CORRECTION_REQUIRED', 'REJECTED', SYSUTCDATETIME(), NEWID(), N'Rechazo de prueba de la solicitud ficticia.');
"@
    $rechazada = Invoke-RestMethod $rutaRevision -Headers $quirofanoRevision
    if ($rechazada.estado -ne 'rechazada' -or $rechazada.motivo -ne 'Rechazo de prueba de la solicitud ficticia.' -or
        $rechazada.pendientesDeEntrega -ne 0) { throw 'La consulta no devolvió el motivo de rechazo y su saldo.' }
    $codigoRechazoAjeno = CodigoHttpGet $rutaRevision 'urgencias'
    if ($codigoRechazoAjeno -ne 404) { throw 'Otro módulo pudo consultar el folio rechazado.' }
    'Verificados: validación del catálogo activo y motivo vigente en la consulta de corrección o rechazo.'

} finally {
    if ($api -and -not $api.HasExited) { Stop-Process -Id $api.Id }
    if ($avisos -and -not $avisos.HasExited) { Stop-Process -Id $avisos.Id }
    Remove-Item -LiteralPath $logApi, $erroresApi, $logAvisos, $erroresAvisos -ErrorAction SilentlyContinue
    EjecutarEnSql 'master' "IF DB_ID(N'$basePrueba') IS NOT NULL BEGIN ALTER DATABASE [$basePrueba] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$basePrueba]; END"
}
