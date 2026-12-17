"""Exercise the Release CLI with a disposable, named-pipe-only MySQL 8 server on Windows."""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import json
import os
import subprocess
import tempfile
import time
import uuid
import argparse
import hashlib

root = Path(__file__).resolve().parents[2]
tool = Path(__file__).parent / 'bin/Release/net8.0/Dcw.DatabaseMigration.dll'
pipe = 'dcw_' + uuid.uuid4().hex
cli = ['mysql', '--no-defaults', '--protocol=PIPE', '--socket='+pipe, '-uroot', '-NB', '--default-character-set=utf8mb4']


def sql(statement):
    return subprocess.run(cli, input=statement, encoding='utf-8', capture_output=True, check=True).stdout.strip()


def run(mode, db='Dcw_Dev', expect=0, empty_splice=False):
    env = dict(os.environ, DOTNET_ENVIRONMENT={'Dcw_Dev':'Development','Dcw_Test':'Test'}[db],
               DCW_MIGRATION_CONNECTION=f'Server=.;Protocol=Pipe;PipeName={pipe};SslMode=None;Database={db};User ID=root;Pooling=false',
               DCW_IDENTITY_MAP=str(mapping), DCW_MIGRATION_REPORT=str(mapping.parent/"report.json"))
    env['DCW_SPLICE_NOT_DEPLOYED'] = '1' if empty_splice else '0'
    result = subprocess.run(['dotnet', tool, mode], capture_output=True, encoding='utf-8', env=env)
    assert result.returncode == expect, result.stderr + result.stdout
    return result.stdout


def script(name):
    return (root / name).read_text(encoding='utf-8-sig')

parser = argparse.ArgumentParser()
parser.add_argument('--backup', type=Path, help='Also restore the approved two-source dump into the disposable server')
parser.add_argument('--sha256', help='Required SHA-256 for the supplied dump')
options = parser.parse_args()
if options.backup and hashlib.sha256(options.backup.read_bytes()).hexdigest() != (options.sha256 or '').lower():
    raise ValueError('Backup SHA-256 mismatch')

with tempfile.TemporaryDirectory(prefix='dcw-rehearsal-') as directory:
    mapping = Path(directory) / 'accounts.json'
    data = Path(directory) / 'mysql'
    mapping.write_text('{}')
    args = ['mysqld','--no-defaults','--datadir='+str(data),'--skip-networking','--mysqlx=OFF','--console']
    subprocess.run(args+['--initialize-insecure'], capture_output=True, check=True)
    with open(Path(directory)/'mysql.log','w') as log:
        service = subprocess.Popen(args+['--enable-named-pipe','--socket='+pipe],stderr=log,creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            for attempt in range(100):
                if subprocess.run(cli,input=b'SELECT 1;',capture_output=True).returncode == 0:
                    break
                time.sleep(.1)
            # Start with a fully recorded v1 schema and a partially populated OPC JSON document.
            sql("CREATE DATABASE Dcw_Test CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci")
            sql("USE Dcw_Test; CREATE TABLE schema_migration_history(module_name VARCHAR(80) PRIMARY KEY,version INT NOT NULL,checksum CHAR(64) NOT NULL,executed_at DATETIME(6) NOT NULL,succeeded BOOLEAN NOT NULL)")
            for source in sorted((root / 'Shared/Station/Database/V1').glob('*.sql')):
                original = source.read_text(encoding='utf-8-sig')
                digest = hashlib.sha256(original.encode()).hexdigest().upper()
                sql('USE Dcw_Test;'+original)
                sql(f"INSERT INTO Dcw_Test.schema_migration_history VALUES ('Unified.{source.name}',1,'{digest}',UTC_TIMESTAMP(),1)")
            sql("""USE Dcw_Test; INSERT INTO opc_server SELECT id,JSON_OBJECT('Port',4849,'AutoConnect',false) FROM station WHERE station_code='CNC_01';
                INSERT INTO opc_node(station_id,NodeId) SELECT id,'upgrade-test' FROM station WHERE station_code='CNC_01'""")
            with ThreadPoolExecutor(max_workers=2) as pool:
                list(pool.map(lambda _: run('--initialize','Dcw_Test'), range(2)))
            assert sql('SELECT COUNT(*) FROM Dcw_Test.user_station_role') == '2'
            assert sql("SELECT COUNT(*) FROM information_schema.columns WHERE table_schema='Dcw_Test' AND BINARY column_name<>BINARY LOWER(column_name)") == '0'
            assert sql("SELECT GROUP_CONCAT(column_name ORDER BY ordinal_position) FROM information_schema.columns WHERE table_schema='Dcw_Test' AND table_name='opc_node' AND ordinal_position<=2")=='id,station_id'
            assert sql("SELECT COUNT(*) FROM Dcw_Test.opc_server WHERE port=4849 AND keep_alive_interval_ms=5000 AND auto_connect=0")=='1'
            assert sql("SELECT COUNT(*) FROM Dcw_Test.opc_node WHERE node_id='upgrade-test'")=='1'
            sql("DELETE FROM Dcw_Test.opc_node WHERE node_id='upgrade-test'")
            sql('ALTER TABLE Dcw_Test.opc_server RENAME COLUMN security_policy TO wrong_config')
            run('--initialize','Dcw_Test',expect=1)
            sql('ALTER TABLE Dcw_Test.opc_server RENAME COLUMN wrong_config TO security_policy')
            sql('DROP TABLE Dcw_Test.opc_server')
            run('--initialize','Dcw_Test')
            for name in ['AACWallProduction','DcwCncStation','SpliceStation']:
                sql('CREATE DATABASE '+name+' CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci')
            sql('USE AACWallProduction; CREATE TABLE station(id BIGINT PRIMARY KEY); CREATE TABLE production_line(id BIGINT PRIMARY KEY); CREATE TABLE workstation_user(Id BIGINT PRIMARY KEY);'+script('Shared/Station/Database/V1/003_production.sql'))
            for name in ['DcwCncStation','SpliceStation']:
                sql('USE '+name+';'+script('Shared/Station/Database/Sql/09_upgrade_workstation_users.sql')+
                    script('Shared/Station/Database/Sql/10_seed_workstation_admin.sql')+
                    script('Shared/Station/Database/Sql/06_create_opc_node.sql')+
                    "INSERT INTO opc_node_group(Name) VALUES ('GroupA'); INSERT INTO opc_node(NodeId,GroupId) VALUES ('ns=2;s=A',1)")
            sql('USE DcwCncStation;'+script('DCW/documents/sql/02_schema_full.sql'))
            sql("INSERT INTO AACWallProduction.project(Code,CreatedAt) VALUES ('ProjectA',UTC_TIMESTAMP())")
            sql("""USE DcwCncStation;
                INSERT INTO project(ProjectName,TotalWalls) VALUES ('Unlinked',1);
                INSERT INTO wall(ProjectId,WallId,ProjectName,Floor,WallName,BimJsonData,PipelineStage,Priority,Status,AuditStatus)
                VALUES (1,'W1','Unlinked',1,'Wall','{}',0,0,2,1);
                INSERT INTO machining_record(WallId,Operator,StartTime,Status) VALUES (1,'admin',UTC_TIMESTAMP(),2);
                """)
            assert 'ADMIN' in run('--check',expect=2)
            mapping.write_text(json.dumps({'ADMIN':'DcwCncStation'}))
            run('--check')
            assert sql("SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name='Dcw_Dev'") == '0'
            sql("""UPDATE DcwCncStation.wall SET BimJsonData=\'{"aacSlices":[{"id":"bad"}]}\' WHERE Id=1""")
            run('--apply',expect=1)
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.workstation_user') == '0'
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.project') == '0'
            sql("UPDATE DcwCncStation.wall SET BimJsonData='{}' WHERE Id=1")
            run('--apply')
            run('--apply')
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.opc_node') == '2'
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.user_station_role') == '2'
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.project') == '2'
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.cnc_wall c JOIN Dcw_Dev.production_order_item i ON i.id=c.production_order_item_id WHERE c.central_version_id=i.wall_version_id') == '1'
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.process_task WHERE process_code=7 AND Status=2') == '1'
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.cnc_machining_record') == '1'
            assert sql('SELECT COUNT(*) FROM DcwCncStation.workstation_user') == '1'
            workflow_env = dict(os.environ, DOTNET_ENVIRONMENT='Test',
                DCW_REHEARSAL_PIPE=f'Server=.;Protocol=Pipe;PipeName={pipe};SslMode=None;Database=Dcw_Test;User ID=root;Pooling=false')
            subprocess.run(['dotnet','test',root/'Test/CncStation.Test','-c','Release','--no-build','--filter',
                'FullyQualifiedName~IsolatedMySqlImportAndRelease'],env=workflow_env,check=True)
            # This fixture runs only inside the disposable named-pipe instance.
            sql("""USE Dcw_Test;
                INSERT INTO production_item_revision(production_order_item_id,revision_no,parent_revision_id,
                   source_process_task_id,station_id,operator_id,reason,schema_version,content_hash,bim_json,created_at)
                WITH RECURSIVE seq(n) AS (SELECT 2 UNION ALL SELECT n+1 FROM seq WHERE n<1000)
                SELECT r.production_order_item_id,seq.n,r.id,r.source_process_task_id,r.station_id,r.operator_id,
                   'fixture',r.schema_version,r.content_hash,r.bim_json,UTC_TIMESTAMP(6)
                FROM production_item_revision r CROSS JOIN seq WHERE r.revision_no=1;
                ANALYZE TABLE production_item_revision""")
            item = int(sql("SELECT MIN(production_order_item_id) FROM Dcw_Test.production_item_revision"))
            plan = sql(f"""USE Dcw_Test; EXPLAIN ANALYZE SELECT revision_no,created_at,reason
                FROM production_item_revision WHERE production_order_item_id={item}
                AND revision_no<800 ORDER BY revision_no DESC LIMIT 20""")
            assert 'ux_item_revision' in plan and 'rows=20' in plan, plan
            print('PASS: 1000-revision history, indexed 20-row page')
            sql("UPDATE Dcw_Test.schema_migration_history SET version=99 LIMIT 1")
            run('--initialize','Dcw_Test',expect=1)
            run('--check',expect=1,empty_splice=True)
            # Only the disposable private named-pipe instance created above is reachable.
            sql('DROP DATABASE SpliceStation; DROP DATABASE Dcw_Dev')
            run('--check',empty_splice=True)
            os.environ['DCW_FIRST_SPLICE_ADMIN']='admin'
            run('--apply',empty_splice=True)
            run('--apply',empty_splice=True)
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.user_station_role') == '2'
            assert sql('SELECT COUNT(*) FROM Dcw_Dev.opc_node') == '1'
            assert sql('SELECT total_walls FROM Dcw_Dev.project WHERE Code="Unlinked"') == '1'
            if options.backup:
                sql('DROP DATABASE Dcw_Dev; DROP DATABASE DcwCncStation; DROP DATABASE AACWallProduction')
                with options.backup.open('rb') as dump:
                    subprocess.run(cli, stdin=dump, stdout=subprocess.DEVNULL, check=True)
                run('--check',empty_splice=True)
                run('--apply',empty_splice=True)
                run('--apply',empty_splice=True)
                assert sql('SELECT COUNT(*) FROM Dcw_Dev.cnc_wall') == sql('SELECT COUNT(*) FROM DcwCncStation.wall')
                print('PASS: restored source backup, previewed and replayed migration in private instance')
            print('PASS: concurrent bootstrap, missing table, incompatible version, conflict preview, migration, repeat and source retention')
        finally:
            subprocess.run(cli,input=b'SHUTDOWN;',capture_output=True)
            try:
                service.wait(timeout=15)
            except subprocess.TimeoutExpired:
                service.terminate()
                service.wait()
