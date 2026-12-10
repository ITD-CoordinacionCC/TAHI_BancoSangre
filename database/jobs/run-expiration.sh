#!/usr/bin/env bash
set -uo pipefail

: "${MSSQL_CADUCIDAD_USUARIO:?Falta usuario del proceso de caducidad}"
: "${MSSQL_CADUCIDAD_PASSWORD:?Falta contraseña del proceso de caducidad}"
: "${MSSQL_CADUCIDAD_OPERADOR_UID:?Falta UID del proceso de caducidad}"
servidor="${MSSQL_CADUCIDAD_SERVIDOR:-sqlserver}"
base="${MSSQL_CADUCIDAD_DATABASE:-BancoSangreDb}"
intervalo="${MSSQL_CADUCIDAD_INTERVALO_SEGUNDOS:-300}"
if [[ ! "$MSSQL_CADUCIDAD_OPERADOR_UID" =~ ^[[:xdigit:]]{8}-[[:xdigit:]]{4}-[[:xdigit:]]{4}-[[:xdigit:]]{4}-[[:xdigit:]]{12}$ ]] ||
   [[ "$MSSQL_CADUCIDAD_OPERADOR_UID" == '00000000-0000-0000-0000-000000000000' ]] ||
   [[ ! "$intervalo" =~ ^[1-9][0-9]*$ ]] || (( intervalo < 10 || intervalo > 86400 )); then
    printf '%s\n' 'Configuración de caducidad inválida.' >&2
    exit 1
fi
export SQLCMDPASSWORD="$MSSQL_CADUCIDAD_PASSWORD"
unset MSSQL_CADUCIDAD_PASSWORD
printf '%s\n' 'Proceso de caducidad iniciado.'
while true; do
    fallo=0
    for (( lote=1; lote<=100; lote++ )); do
        if ! respuesta=$(/opt/mssql-tools18/bin/sqlcmd -S "$servidor" -U "$MSSQL_CADUCIDAD_USUARIO" -d "$base" -C -b -l 10 -t 30 -h -1 -W \
            -Q "SET NOCOUNT ON; EXEC inv.ExpireBloodUnits @operador = '$MSSQL_CADUCIDAD_OPERADOR_UID';" 2>&1); then
            printf '%s\n' 'No se pudo ejecutar el proceso de caducidad; se reintentará.' >&2
            fallo=1
            break
        fi
        cantidad="$(printf '%s' "$respuesta" | tr -d '[:space:]')"
        if [[ ! "$cantidad" =~ ^[0-9]+$ ]] || (( cantidad > 100 )); then
            printf '%s\n' 'Respuesta inesperada del proceso de caducidad; se reintentará.' >&2
            fallo=1
            break
        fi
        if (( cantidad > 0 )); then printf 'Unidades vencidas procesadas: %s\n' "$cantidad"; fi
        if (( cantidad < 100 )); then break; fi
    done
    if (( fallo )); then
        sleep 60
    else
        printf '%s\n' 'Revisión de caducidad completada.'
        sleep "$intervalo"
    fi
done
