param([string]$RepoRoot = 'D:\KayipEsya-Phase5-33-MessageEditing')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $RepoRoot
$root = (Get-Location).Path
$dir = Join-Path $root 'tests/e2e'
$python = (Get-Command python -ErrorAction Stop).Source
if (!(Test-Path -LiteralPath (Join-Path $root 'KayipEsya.slnx'))) { throw 'Unexpected repo root.' }
if (!(Test-Path -LiteralPath (Join-Path $dir 'RegistrationEvidenceFixture.ps1'))) { throw 'Missing registration fixture.' }
if ($env:PYTHONOPTIMIZE) { throw 'Python assertions must be enabled.' }
$cases = @(
    @{Mode='security'; File='Run-MessageMutationSmoke.ps1'},
    @{Mode='race'; File='Run-MessageMutationRaceSmoke.ps1'}
)
foreach ($case in $cases) {
    if (!(Test-Path -LiteralPath (Join-Path $dir $case.File))) { throw ('Missing test: '+$case.File) }
}
$generator = @'
import pathlib, sys, re
source=pathlib.Path(sys.argv[1]).read_text(encoding='utf-8-sig')
target=pathlib.Path(sys.argv[2])
mode=sys.argv[3]
assert mode in ('security','race')
def replace(old,new):
    global source
    assert source.count(old)==1, ('unexpected anchor',old,source.count(old))
    source=source.replace(old,new)
def block(name,body):
    global source
    pat=r"(?ms)(^    \$"+name+r" = @'\n).*?(^'@)"
    source,n=re.subn(pat,lambda m:m[1]+body.strip()+'\n'+m[2],source)
    assert n==1,name
replace("$env:Database__Provider = 'Sqlite'",'''$env:Database__Provider = 'Postgres'
    $env:Database__ApplyPostgresMigrationsOnStartup = 'true'
    if ($env:KE_MESSAGE_TEST_CONTAINER -notmatch '^ke-msg-pg-[a-f0-9]{12}$' -or
        $env:ConnectionStrings__Postgres -notmatch '^Host=127\\.0\\.0\\.1;Port=[0-9]+;Database=message_synthetic;Username=postgres;Password=[a-f0-9]{32}$') {
        throw 'Unsafe PostgreSQL test configuration.'
    }''')
replace("Check 'Temporary SQLite database was created' (Test-Path $databaseFile)",'''$migrationIds = @('SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";' | docker exec -i $env:KE_MESSAGE_TEST_CONTAINER psql -X -w -q -A -t -U postgres -d message_synthetic -v ON_ERROR_STOP=1)
    if ($LASTEXITCODE -ne 0) { throw 'Migration query failed.' }
    $expectedIds = @(Get-ChildItem (Join-Path $RepoRoot 'src/KayipEsya.Api/Data/PostgresMigrations') -File -Filter '*.cs' | Where-Object { $_.Name -match '^\\d{14}_.*\\.cs$' -and $_.Name -notmatch '\\.Designer\\.cs$' } | ForEach-Object { $_.BaseName } | Sort-Object)
    if ($expectedIds.Count -lt 15 -or $expectedIds -notcontains '20261129100829_PostgresMessageEditDelete' -or @(Compare-Object $expectedIds $migrationIds -CaseSensitive).Count -ne 0) { throw 'PostgreSQL migration identities differ.' }
    Check 'All expected PostgreSQL migration identities verified' $true''')
# The fixture is invoked with a path argument (unused for PG), two synthetic emails and a UUID.
helper='''import os, re, subprocess, json, uuid
name=os.environ['KE_MESSAGE_TEST_CONTAINER']
assert re.fullmatch(r'ke-msg-pg-[a-f0-9]{12}',name)
def sql(q):
    result=subprocess.run(['docker','exec','-i',name,'psql','-X','-w','-q','-A','-t','-U','postgres','-d','message_synthetic','-v','ON_ERROR_STOP=1'],input=q+';\\n',text=True,encoding='utf-8',stdout=subprocess.PIPE,check=True,timeout=30)
    return result.stdout.strip()
def uid(x): return str(uuid.UUID(x))
def email(x):
    assert re.fullmatch(r'(lost|found|stranger)-[a-f0-9]{12}@example\\.test',x)
    return x
'''
seed=helper+'''import sys
assert sql('SELECT count(*) FROM "Users"')=='3'
a,b=[uid(sql(f\"SELECT \\\"Id\\\" FROM \\\"Users\\\" WHERE \\\"Email\\\"='{email(x)}'\")) for x in sys.argv[2:4]]
loc=uid(sys.argv[4]); assignment=str(uuid.uuid4())
sql(f\"\"\"BEGIN;
UPDATE "Users" SET "Role"=1 WHERE "Id"='{b}';
INSERT INTO "PickupLocations" ("Id","Name","BuildingName","Latitude","Longitude","IsVerified","IsActive","CreatedAtUtc") VALUES ('{loc}','Synthetic point','Synthetic building',38,32,true,true,now());
INSERT INTO "PickupLocationStaff" ("Id","PickupLocationId","UserId","AssignedByUserId","IsActive","AssignedAtUtc") VALUES ('{assignment}','{loc}','{b}','{a}',true,now());
COMMIT\"\"\")
assert sql(f\"SELECT count(*) FROM \\\"PickupLocationStaff\\\" WHERE \\\"Id\\\"='{assignment}' AND \\\"IsActive\\\"\")=='1'
'''
block('seed',seed)
if mode=='security':
    verify=helper+'''import sys
for table,mid in [('ClaimMessages',sys.argv[2]),('PickupConversationMessages',sys.argv[3])]:
    mid=uid(mid)
    assert sql(f\"SELECT count(*) FROM \\\"{table}\\\" WHERE \\\"Id\\\"='{mid}' AND \\\"Body\\\"='' AND \\\"Revision\\\"=2 AND \\\"EditedAtUtc\\\" IS NOT NULL AND \\\"DeletedAtUtc\\\" IS NOT NULL\")=='1',table
loc=uid(sys.argv[4])
assert sql(f\"WITH changed AS (UPDATE \\\"PickupLocationStaff\\\" SET \\\"IsActive\\\"=false WHERE \\\"PickupLocationId\\\"='{loc}' RETURNING 1) SELECT count(*) FROM changed\")=='1'
'''
    block('verify',verify)
    replace('Both deleted bodies empty in database; integrity verified','Both deleted bodies empty in PostgreSQL; assignment revoked')
    replace('MESSAGE MUTATION SQLITE SMOKE PASSED','MESSAGE MUTATION POSTGRES SMOKE PASSED')
else:
    m=re.search(r"(?ms)^    \$raceCode = @'\n(.*?)^'@",source); assert m
    race=m[1]
    start=race.index('p=pathlib.Path'); end=race.index('checks=0',start)
    race=race[:start]+helper+'\n'+race[end:]
    start=race.index('def row(');end=race.index('def exercise(',start)
    race=race[:start]+'''def row(table,mid):
    mid=uid(mid)
    data=json.loads(sql(f'SELECT json_build_array("Body","Revision","EditedAtUtc","DeletedAtUtc") FROM "{table}" WHERE "Id"=\\'{mid}\\''))
    assert len(data)==4
    return data

'''+race[end:]
    start=race.index('    # Seed ONLY');end=race.index('    status,deleted=',start)
    race=race[:start]+'''    # Seed only the temporary PostgreSQL container; reuse existing parent and sender.
    mid=uid(mid)
    parent,sender=map(uid,json.loads(sql(f'SELECT json_build_array("{fk}","SenderId") FROM "{table}" WHERE "Id"=\\'{mid}\\'')))
    assert sql(f'SELECT count(*) FROM "{table}" WHERE "{fk}"=\\'{parent}\\'')=='2'
    values=','.join(f"('{uuid.uuid4()}','{parent}','{sender}','Synthetic quota fixture',now(),0)" for _ in range(98))
    sql(f'INSERT INTO "{table}" ("Id","{fk}","SenderId","Body","CreatedAtUtc","Revision") VALUES '+values)
'''+race[end:]
    start=race.index('    with sqlite3.connect',race.index('    status,deleted='));end=race.index("    check(label+' exactly",start)
    race=race[:start]+'''    n=int(sql(f'SELECT count(*) FROM "{table}" WHERE "{fk}"=\\'{parent}\\''))
'''+race[end:]
    start=race.index('with sqlite3.connect',race.index("exercise('Pickup'"));end=race.index('assert checks==21',start)
    race=race[:start]+'''check('PostgreSQL message foreign keys validated',sql("SELECT count(*) FROM pg_constraint WHERE contype='f' AND NOT convalidated AND conrelid IN ('\\\"ClaimMessages\\\"'::regclass,'\\\"PickupConversationMessages\\\"'::regclass)")=='0')
'''+race[end:]
    race=race.replace('pathlib, sqlite3, sys','pathlib, sys')
    block('raceCode',race)
    replace('MESSAGE MUTATION RACE AND QUOTA SQLITE PASSED','MESSAGE MUTATION RACE AND QUOTA POSTGRES PASSED')
for name in ['seed','verify','raceCode']:
    m=re.search(r"(?ms)^    \$"+name+r" = @'\n(.*?)^'@",source)
    if m: compile(m[1],name,'exec')
source=source.replace('KayipEsya-MessageMutation-','KayipEsya-PgMessageMutation-').replace('temporary SQLite database','temporary PostgreSQL database').replace('The production/development SQLite database was not touched.','Existing databases were not targeted by this test.')
# Keep registration helper lookup anchored to the original E2E directory via the temporary script location.
target.write_text(source,encoding='utf-8-sig')
print('[OK] Generated PostgreSQL test and validated embedded Python syntax:',mode)
'@
$runner = Join-Path $dir 'Run-PostgresMessageMutationSmoke.ps1'
if ([IO.Path]::GetFullPath($PSCommandPath) -ne [IO.Path]::GetFullPath($runner)) {
    if ((git branch --show-current) -ne 'feature/campus-journey-phase5-33-message-edit-delete') { throw 'Unexpected development branch.' }
    if (Test-Path -LiteralPath $runner) {
        if ((Get-FileHash -LiteralPath $runner).Hash -ne (Get-FileHash -LiteralPath $PSCommandPath).Hash) { throw 'Different PostgreSQL test runner already exists.' }
    } else { Copy-Item -LiteralPath $PSCommandPath -Destination $runner }
}
$image = (docker image inspect 'postgres:17-alpine' --format '{{.Id}}' | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $image -notmatch '^sha256:[a-f0-9]{64}$') { throw 'Local PostgreSQL 17 image unavailable.' }
$keys = @('POSTGRES_PASSWORD','KE_MESSAGE_TEST_CONTAINER','ConnectionStrings__Postgres')
$saved = @{}
foreach ($key in $keys) { $saved[$key] = [Environment]::GetEnvironmentVariable($key,'Process') }
$genPath = Join-Path $env:TEMP ('ke-msg-generator-'+[guid]::NewGuid().ToString('N')+'.py')
try {
    [IO.File]::WriteAllText($genPath,$generator,[Text.UTF8Encoding]::new($false))
    foreach ($case in $cases) {
        $name = 'ke-msg-pg-'+[guid]::NewGuid().ToString('N').Substring(0,12)
        $launch = Join-Path $dir ($name+'.ps1')
        $containerId = $null
        try {
            Write-Host "`n=== POSTGRES $($case.Mode) ===" -ForegroundColor Cyan
            & $python $genPath (Join-Path $dir $case.File) $launch $case.Mode
            if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL test generation failed.' }
            $tokens=$null; $errors=$null
            $null=[System.Management.Automation.Language.Parser]::ParseFile($launch,[ref]$tokens,[ref]$errors)
            if (@($errors).Count -gt 0) { $errors | Format-List Message,Extent | Out-Host; throw 'Generated test syntax invalid.' }
            $password = [guid]::NewGuid().ToString('N')
            $env:POSTGRES_PASSWORD = $password
            $env:KE_MESSAGE_TEST_CONTAINER = $name
            $id = (docker run -d --pull never --name $name --publish '127.0.0.1::5432' --tmpfs '/var/lib/postgresql/data:rw,size=512m,mode=0700' --env POSTGRES_PASSWORD --env POSTGRES_DB=message_synthetic $image | Out-String).Trim()
            if ($LASTEXITCODE -ne 0 -or $id -notmatch '^[a-f0-9]{64}$') { throw 'Temporary container startup failed.' }
            $containerId = $id
            $mapped = (docker port $containerId 5432/tcp | Out-String).Trim()
            if ($LASTEXITCODE -ne 0 -or $mapped -notmatch '^127\.0\.0\.1:([0-9]+)$') { throw 'Unsafe port mapping.' }
            $port = [int]$Matches[1]
            if ($port -lt 1024 -or $port -in @(5432,5433,5434)) { throw 'Unsafe PostgreSQL port.' }
            $ready = $false
            for ($i=0; $i -lt 120; $i++) {
                docker exec $containerId pg_isready -h 127.0.0.1 -U postgres -d message_synthetic *> $null
                if ($LASTEXITCODE -eq 0) { $ready=$true; break }
                Start-Sleep -Milliseconds 500
            }
            if (!$ready) { throw 'Scratch PostgreSQL not ready.' }
            $env:ConnectionStrings__Postgres = "Host=127.0.0.1;Port=$port;Database=message_synthetic;Username=postgres;Password=$password"
            Write-Host "[OK] Scratch PostgreSQL on loopback port $port (not 5434)" -ForegroundColor Green
            powershell.exe -NoProfile -ExecutionPolicy Bypass -File $launch -RepoRoot $root
            if ($LASTEXITCODE -ne 0) { throw "PostgreSQL $($case.Mode) failed." }
        }
        finally {
            if (Test-Path -LiteralPath $launch) { Remove-Item -LiteralPath $launch }
            if ($containerId) {
                docker rm -f -v $containerId | Out-Null
                if ($LASTEXITCODE -ne 0) { throw 'Scratch container cleanup failed.' }
                Write-Host '[OK] Scratch container removed' -ForegroundColor Green
            }
        }
    }
}
finally {
    foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key,$saved[$key],'Process') }
    if (Test-Path -LiteralPath $genPath) { Remove-Item -LiteralPath $genPath }
}
git diff --check
if ($LASTEXITCODE -ne 0) { throw 'Git diff check failed.' }
Write-Host "`nMESSAGE MUTATION POSTGRES SECURITY AND RACE CHECKS PASSED" -ForegroundColor Green
