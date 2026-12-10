#!/usr/bin/env python3
"""Provisiona una réplica local de lectura en instancias Docker nuevas.

No modifica grupos, certificados, endpoints ni usuarios existentes. Si una etapa
falla, conserva respaldo, credenciales y estado parcial para revisión manual.
"""
import argparse
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import sys
import time

SQLCMD = 'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -h -1 -W'
repo = Path(__file__).resolve().parent.parent
secret_values = []


def run(args, data=None, timeout=120):
    try:
        result = subprocess.run(args, input=data, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=timeout)
    except (OSError, subprocess.TimeoutExpired) as error:
        raise RuntimeError(f'No se pudo ejecutar Docker: {type(error).__name__}.') from error
    if result.returncode:
        detail = (result.stdout + result.stderr).decode('utf-8', errors='replace')
        for value in secret_values:
            detail = detail.replace(value, '[oculto]')
        raise RuntimeError(f'Falló una operación de Docker o SQL Server: {detail.strip()[:1200]}')
    return result.stdout


def sql(container, statement, timeout=120):
    output = run(['docker', 'exec', '-i', container, '/bin/bash', '-lc', SQLCMD],
                 (statement + '\nGO\n').encode('utf-8'), timeout)
    return output.decode('utf-8', errors='replace').strip()


def scalar(container, statement):
    result = sql(container, 'SET NOCOUNT ON; ' + statement)
    return result.splitlines()[-1].strip() if result else ''


def check_name(value, pattern, title):
    if not re.fullmatch(pattern, value):
        raise ValueError(f'{title} contiene caracteres no admitidos.')
    return value


def main():
    parser = argparse.ArgumentParser(description='Configura una réplica local para desarrollo; no proporciona alta disponibilidad.')
    parser.add_argument('--secretos', required=True, help='Ruta NUEVA fuera del repositorio para las credenciales generadas.')
    parser.add_argument('--primaria', default='banco-sangre-sqlserver')
    parser.add_argument('--secundaria', default='banco-sangre-replica')
    parser.add_argument('--nombre-primaria', default='bs-primary')
    parser.add_argument('--nombre-secundaria', default='bs-replica')
    parser.add_argument('--base', default='BancoSangreDb')
    args = parser.parse_args()
    for value in (args.primaria, args.secundaria):
        check_name(value, r'[A-Za-z0-9][A-Za-z0-9_.-]{0,127}', 'El contenedor')
    for value in (args.nombre_primaria, args.nombre_secundaria):
        check_name(value, r'[A-Za-z0-9][A-Za-z0-9-]{0,14}', 'El nombre de SQL Server')
    base = check_name(args.base, r'[A-Za-z][A-Za-z0-9_]{0,59}', 'La base')
    if args.primaria == args.secundaria or args.nombre_primaria.lower() == args.nombre_secundaria.lower():
        raise ValueError('Las dos instancias deben ser distintas.')
    path = Path(args.secretos).expanduser().resolve()
    if path.is_relative_to(repo) or path.exists():
        raise ValueError('El archivo de credenciales debe ser nuevo y estar fuera del repositorio.')
    if not path.parent.is_dir():
        raise ValueError('La carpeta para las credenciales debe existir.')

    for container, expected in ((args.primaria, args.nombre_primaria), (args.secundaria, args.nombre_secundaria)):
        actual = scalar(container, "SELECT CONVERT(varchar(128), SERVERPROPERTY('ServerName')); ")
        if actual.lower() != expected.lower():
            raise RuntimeError(f'El nombre SQL de {container} no coincide con {expected}; no se hizo ningún cambio.')
        clean = scalar(container, "SELECT CASE WHEN SERVERPROPERTY('IsHadrEnabled')=1"
            " AND NOT EXISTS (SELECT 1 FROM sys.availability_groups)"
            " AND NOT EXISTS (SELECT 1 FROM sys.database_mirroring_endpoints)"
            " AND NOT EXISTS (SELECT 1 FROM master.sys.symmetric_keys WHERE name='##MS_DatabaseMasterKey##')"
            " AND NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name='BancoSangreReplicaLectura')"
            " THEN 'SI' ELSE 'NO' END;")
        if clean != 'SI':
            raise RuntimeError(f'{container} ya tiene configuración HADR, clave maestra o usuario de lectura; no se hizo ningún cambio.')
        if scalar(container, "SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=1 THEN 'SI' ELSE 'NO' END;") != 'SI':
            raise RuntimeError(f'La instancia {container} requiere una cuenta administradora para la preparación inicial.')
    if scalar(args.primaria, f"SELECT CASE WHEN DB_ID('{base}') IS NOT NULL AND DATABASEPROPERTYEX('{base}','Status')='ONLINE' THEN 'SI' ELSE 'NO' END;") != 'SI':
        raise RuntimeError('La base primaria no existe o no está en línea.')
    if scalar(args.secundaria, f"SELECT CASE WHEN DB_ID('{base}') IS NULL THEN 'SI' ELSE 'NO' END;") != 'SI':
        raise RuntimeError('La base ya existe en la secundaria; no se sobrescribirá.')
    if scalar(args.primaria, f"USE [{base}]; SELECT CASE WHEN DATABASE_PRINCIPAL_ID('BancoSangreReplicaLectura') IS NULL THEN 'SI' ELSE 'NO' END;") != 'SI':
        raise RuntimeError('El usuario de lectura ya existe en la base primaria.')
    if scalar(args.primaria, f"USE [{base}]; SELECT CASE WHEN OBJECT_ID('don.Donor','U') IS NOT NULL AND OBJECT_ID('don.DonorEvaluation','U') IS NOT NULL AND OBJECT_ID('don.Donation','U') IS NOT NULL THEN 'SI' ELSE 'NO' END;") != 'SI':
        raise RuntimeError('La base no contiene las tablas requeridas; aplica el esquema y las migraciones antes de continuar.')

    master = 'A1!' + secrets.token_hex(24)
    private = 'A1!' + secrets.token_hex(24)
    reader = 'A1!' + secrets.token_hex(24)
    secret_values.extend([master, private, reader])
    credentials = {'master_key_password': master, 'certificate_password': private,
                   'read_user': 'BancoSangreReplicaLectura', 'read_password': reader}
    with os.fdopen(os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), 'w', encoding='utf-8') as stream:
        json.dump(credentials, stream, indent=2)
    print(f'Credenciales locales guardadas en {path}. No las compartas ni las subas a Git.', flush=True)
    tag = secrets.token_hex(8)
    backup = f'/var/opt/mssql/data/{base}_antes_replica_{tag}.bak'
    cer = f'/var/opt/mssql/data/banco_sangre_{tag}.cer'
    key = f'/var/opt/mssql/data/banco_sangre_{tag}.pvk'
    print('Preparando un respaldo verificado de la base primaria...', flush=True)
    sql(args.primaria, f"ALTER DATABASE [{base}] SET RECOVERY FULL; BACKUP DATABASE [{base}] TO DISK=N'{backup}'; RESTORE VERIFYONLY FROM DISK=N'{backup}';", 300)
    print('Creando una cuenta limitada para las estadísticas...', flush=True)
    sql(args.primaria, f"CREATE LOGIN BancoSangreReplicaLectura WITH PASSWORD='{reader}', CHECK_POLICY=ON; USE [{base}]; CREATE USER BancoSangreReplicaLectura FOR LOGIN BancoSangreReplicaLectura; GRANT SELECT ON OBJECT::don.Donor TO BancoSangreReplicaLectura; GRANT SELECT ON OBJECT::don.DonorEvaluation TO BancoSangreReplicaLectura; GRANT SELECT ON OBJECT::don.Donation TO BancoSangreReplicaLectura;")
    sid = scalar(args.primaria, "SELECT CONVERT(varchar(172),sid,1) FROM sys.server_principals WHERE name='BancoSangreReplicaLectura';")
    if not re.fullmatch(r'0x[0-9A-Fa-f]+', sid):
        raise RuntimeError('No se pudo obtener el SID de lectura; revisa el estado parcial antes de reintentar.')
    sql(args.secundaria, f"CREATE LOGIN BancoSangreReplicaLectura WITH PASSWORD='{reader}', SID={sid}, CHECK_POLICY=ON;")
    print('Configurando certificados y comunicación entre instancias...', flush=True)
    sql(args.primaria, f"USE master; CREATE MASTER KEY ENCRYPTION BY PASSWORD='{master}'; CREATE CERTIFICATE bs_hadr_certificate WITH SUBJECT='Banco de Sangre HADR'; BACKUP CERTIFICATE bs_hadr_certificate TO FILE='{cer}' WITH PRIVATE KEY (FILE='{key}', ENCRYPTION BY PASSWORD='{private}');")
    for file in (cer, key):
        archive = run(['docker', 'cp', f'{args.primaria}:{file}', '-'])
        run(['docker', 'cp', '-a', '-', f'{args.secundaria}:/var/opt/mssql/data/'], archive)
    sql(args.secundaria, f"USE master; CREATE MASTER KEY ENCRYPTION BY PASSWORD='{master}'; CREATE CERTIFICATE bs_hadr_certificate FROM FILE='{cer}' WITH PRIVATE KEY (FILE='{key}', DECRYPTION BY PASSWORD='{private}');")
    endpoint = "CREATE ENDPOINT bs_hadr_endpoint AS TCP (LISTENER_PORT=5022) FOR DATABASE_MIRRORING (ROLE=ALL, AUTHENTICATION=CERTIFICATE bs_hadr_certificate, ENCRYPTION=REQUIRED ALGORITHM AES); ALTER ENDPOINT bs_hadr_endpoint STATE=STARTED;"
    sql(args.primaria, endpoint)
    sql(args.secundaria, endpoint)
    print('Creando el grupo de lectura y sincronizando la base...', flush=True)
    group = f"""CREATE AVAILABILITY GROUP BancoSangreLectura WITH (CLUSTER_TYPE=NONE)
        FOR REPLICA ON N'{args.nombre_primaria}' WITH (ENDPOINT_URL=N'tcp://{args.nombre_primaria}:5022',
          AVAILABILITY_MODE=ASYNCHRONOUS_COMMIT, FAILOVER_MODE=MANUAL, SEEDING_MODE=AUTOMATIC, SECONDARY_ROLE(ALLOW_CONNECTIONS=ALL)),
        N'{args.nombre_secundaria}' WITH (ENDPOINT_URL=N'tcp://{args.nombre_secundaria}:5022',
          AVAILABILITY_MODE=ASYNCHRONOUS_COMMIT, FAILOVER_MODE=MANUAL, SEEDING_MODE=AUTOMATIC, SECONDARY_ROLE(ALLOW_CONNECTIONS=ALL));"""
    sql(args.primaria, group)
    sql(args.secundaria, 'ALTER AVAILABILITY GROUP BancoSangreLectura JOIN WITH (CLUSTER_TYPE=NONE); ALTER AVAILABILITY GROUP BancoSangreLectura GRANT CREATE ANY DATABASE;')
    sql(args.primaria, f'ALTER AVAILABILITY GROUP BancoSangreLectura ADD DATABASE [{base}];')
    deadline = time.monotonic() + 240
    while time.monotonic() < deadline:
        state = scalar(args.secundaria, f"SELECT CASE WHEN EXISTS (SELECT 1 FROM sys.dm_hadr_database_replica_states s JOIN sys.databases d ON d.database_id=s.database_id WHERE d.name='{base}' AND s.is_local=1 AND s.synchronization_health_desc='HEALTHY') THEN 'SI' ELSE 'NO' END;")
        if state == 'SI':
            print('Réplica de lectura sincronizando y saludable. La conmutación automática no está configurada.', flush=True)
            print(f'El respaldo permanece en el volumen de SQL Server: {backup}', flush=True)
            return
        time.sleep(5)
    raise RuntimeError('La réplica no alcanzó el estado saludable dentro del tiempo esperado; revisa la configuración parcial.')


if __name__ == '__main__':
    try:
        main()
    except (RuntimeError, ValueError, OSError) as error:
        print(f'Error: {error}', file=sys.stderr)
        print('No se eliminó ninguna base ni se deshizo una instalación parcial.', file=sys.stderr)
        sys.exit(1)
