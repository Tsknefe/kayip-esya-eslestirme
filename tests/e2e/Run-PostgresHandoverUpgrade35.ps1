# Adim 35.4.4 - Rehearse existing backup upgrade 4 -> 11 with handover tokens in isolated scratch PostgreSQL.
# Windows PowerShell 5.1; .NET 10; Docker postgres:17-alpine.
# NEVER connects to the real Compose database. Does not stop/delete/change it or its volume.
param(
    [string]$RepoRoot = '',
    [string]$BackupPath = ''
)
$ErrorActionPreference = 'Stop'
$script:container = 'ke-pg3544-' + [Guid]::NewGuid().ToString('N').Substring(0,12)
$script:started = $false
$script:checks = 0
$script:tmp = Join-Path ([IO.Path]::GetTempPath()) ('KE-PG3544-' + [Guid]::NewGuid().ToString('N'))
$script:pgUser = 'ketest'
$script:pgDatabase = 'ketest'
$script:expectedIds = @(
    '20261109110301_PostgresInitial',
    '20261110143000_PostgresAdminRolesAndAudit',
    '20261110171500_PostgresModerationCases',
    '20261110180000_PostgresReportVisibility',
    '20261117150000_PostgresClaimMessages',
    '20261118070125_PostgresPickupLocationsAndStaff',
    '20261118091124_PostgresPickupLocationAuditLogs',
    '20261118183742_PostgresReportMapCoordinates',
    '20261119064155_PostgresPickupConversations',
    '20261119124922_PostgresUserNotifications'
)
function Verify([string]$label, [bool]$ok) {
    if (-not $ok) { throw ('UPGRADE REHEARSAL STOPPED: ' + $label) }
    $script:checks++
    Write-Host ('[OK] ' + $label) -ForegroundColor Green
}
function Pg([string]$query) {
    # Pipe SQL through standard input to preserve quoted PostgreSQL identifiers in Windows PS 5.1.
    $result = $query | & docker exec -i $script:container psql -X -q -A -t -v ON_ERROR_STOP=1 -U $script:pgUser -d $script:pgDatabase 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw ('Scratch PostgreSQL query failed: ' + ($result | Out-String))
    }
    return ($result | Out-String).Trim()
}
function PgCount([string]$query) {
    $result = Pg $query
    if ($result -notmatch '^[0-9]+$') { throw ('Unexpected count result: ' + $result) }
    return [long]$result
}
function Get-PgMigrationHistory {
    # "history" is a built-in PowerShell alias for Get-History, which takes
    # precedence over a function called History and silently returns no rows
    # when this test is launched as a fresh -File process.
    $raw = Pg 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";'
    $rows = @($raw -split '\r?\n' | Where-Object { $_.Trim().Length -gt 0 })
    $dbCount = PgCount 'SELECT count(*) FROM public."__EFMigrationsHistory";'
    if ($rows.Count -ne $dbCount) {
        throw ('Migration history read mismatch: rows=' + $rows.Count + ', SQL count=' + $dbCount)
    }
    return $rows
}
function Fingerprint([string]$table) {
    # Report Latitude/Longitude columns are introduced by the new migration.
    # Remove ONLY these new keys from JSONB before comparing original row contents.
    switch ($table) {
        'Users' { $expression = 'to_jsonb(t)::text' }
        'Reports' { $expression = "(to_jsonb(t) - 'Latitude' - 'Longitude')::text" }
        'OwnershipClaims' { $expression = 'to_jsonb(t)::text' }
        default { throw 'Unexpected fingerprint table' }
    }
    $query = 'SELECT md5(COALESCE(string_agg(' + $expression +
        ', ''|'' ORDER BY t."Id"::text), '''')) FROM public."' + $table + '" t;'
    $hash = Pg $query
    if ($hash -notmatch '^[a-f0-9]{32}$') { throw 'Invalid row fingerprint' }
    return $hash
}
try {
    Write-Host '1) Local inputs only - NO connection to live PostgreSQL' -ForegroundColor Cyan
    if (-not $RepoRoot) { $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path }
    $RepoRoot = [IO.Path]::GetFullPath($RepoRoot)
    $project = Join-Path $RepoRoot 'src\KayipEsya.Api'
    $migrationsDir = Join-Path $project 'Data\PostgresMigrations'
    Verify 'Project and migrations folder found' ((Test-Path $project) -and (Test-Path $migrationsDir))
    $headBranch = (& git -C $RepoRoot branch --show-current | Out-String).Trim()
    Verify 'Correct handover feature branch' ($headBranch -eq 'feature/step35-4-secure-handover')

    # New migration scaffolds and the two updated snapshots are intentionally
    # local and uncommitted. Reject unrelated changes before this test.
    $sqliteMigrationsDir = Join-Path $project 'Data\Migrations'
    $sqliteFiles = @(Get-ChildItem -LiteralPath $sqliteMigrationsDir -Filter '*_AddClaimHandoverTokens.cs' -File)
    $pgFiles = @(Get-ChildItem -LiteralPath $migrationsDir -Filter '*_PostgresClaimHandoverTokens.cs' -File)
    Verify 'Exactly one SQLite and one PostgreSQL handover migration exists' (
        $sqliteFiles.Count -eq 1 -and $pgFiles.Count -eq 1
    )
    $pgMigrationId = [IO.Path]::GetFileNameWithoutExtension($pgFiles[0].Name)
    Verify 'Handover migration identifier has safe format' (
        $pgMigrationId -match '^20[0-9]{12}_PostgresClaimHandoverTokens$'
    )
    $script:expectedIds += $pgMigrationId
    $allowed = @(
        'src/KayipEsya.Api/Data/Migrations/AppDbContextModelSnapshot.cs',
        'src/KayipEsya.Api/Data/PostgresMigrations/PostgresAppDbContextModelSnapshot.cs',
        ('src/KayipEsya.Api/Data/Migrations/' + $sqliteFiles[0].Name),
        ('src/KayipEsya.Api/Data/Migrations/' + ($sqliteFiles[0].BaseName + '.Designer.cs')),
        ('src/KayipEsya.Api/Data/PostgresMigrations/' + $pgFiles[0].Name),
        ('src/KayipEsya.Api/Data/PostgresMigrations/' + ($pgFiles[0].BaseName + '.Designer.cs'))
    )
    $before = @(& git -C $RepoRoot status --porcelain=v1 | Sort-Object)
    if ($LASTEXITCODE -ne 0) { throw 'Git status failed' }
    $paths = @($before | ForEach-Object { $_.Substring(3).Replace('\', '/') } | Sort-Object)
    Verify 'Only two snapshots and four scaffolded migrations are uncommitted' (
        $before.Count -eq 6 -and
        (($paths -join '|') -ceq (($allowed | Sort-Object) -join '|'))
    )

    $discovered = @(
        Get-ChildItem -LiteralPath $migrationsDir -Filter '*.cs' -File |
        Select-String -Pattern '\[Migration\("([^"]+)"\)\]' |
        ForEach-Object { $_.Matches[0].Groups[1].Value } |
        Sort-Object -Unique
    )
    Verify 'Exactly the expected eleven PostgreSQL migrations' (
        ($discovered.Count -eq 11) -and
        (($discovered -join '|') -ceq (($script:expectedIds | Sort-Object) -join '|'))
    )

    if (-not $BackupPath) {
        $backupDir = 'D:\KayipEsya-Backups'
        Verify 'Local backup directory found' (Test-Path -LiteralPath $backupDir)
        $candidate = @(
            Get-ChildItem -LiteralPath $backupDir -Filter 'kayipesya_pg17_*.dump' -File |
            Sort-Object Name -Descending
        )
        Verify 'At least one PostgreSQL backup found' ($candidate.Count -gt 0)
        $BackupPath = $candidate[0].FullName
    }
    $BackupPath = [IO.Path]::GetFullPath($BackupPath)
    Verify 'Backup file exists and is .dump' (
        (Test-Path -LiteralPath $BackupPath -PathType Leaf) -and
        ([IO.Path]::GetExtension($BackupPath) -ieq '.dump')
    )
    $stream = [IO.File]::OpenRead($BackupPath)
    try { $magic = New-Object byte[] 5; $n = $stream.Read($magic,0,5) }
    finally { $stream.Dispose() }
    Verify 'Backup has PGDMP custom-archive header' (
        $n -eq 5 -and [Text.Encoding]::ASCII.GetString($magic) -ceq 'PGDMP'
    )
    $backupSha = (Get-FileHash -LiteralPath $BackupPath -Algorithm SHA256).Hash
    Write-Host ('Backup: ' + $BackupPath)
    Write-Host ('SHA256: ' + $backupSha)

    Write-Host '2) Generate PENDING migration SQL offline (no PostgreSQL connection)' -ForegroundColor Cyan
    New-Item -Path $script:tmp -ItemType Directory -Force | Out-Null
    $sqlPath = Join-Path $script:tmp 'pending-7-handover-idempotent.sql'
    & dotnet build $project -c Debug --nologo -v:q
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed' }

    $efArgs = @(
        'ef','migrations','script',
        '20261110180000_PostgresReportVisibility',
        '--context','PostgresAppDbContext',
        '--project',$project,
        '--startup-project',$project,
        '--no-build','--idempotent','--output',$sqlPath
    )
    & dotnet @efArgs
    if ($LASTEXITCODE -ne 0) { throw 'Offline SQL generation failed' }
    Verify 'Idempotent SQL generated' (
        (Test-Path -LiteralPath $sqlPath) -and
        (Get-Item -LiteralPath $sqlPath).Length -gt 100
    )
    $sqlText = [IO.File]::ReadAllText($sqlPath)
    foreach ($migration in $script:expectedIds[4..10]) {
        Verify ('SQL includes ' + $migration) $sqlText.Contains($migration)
    }
    Verify 'No direct destructive DDL/DML in generated pending SQL' (
        -not [regex]::IsMatch($sqlText,
            '(?im)^\s*(?:DROP\s+(?:TABLE|COLUMN|SCHEMA)|TRUNCATE\s+|DELETE\s+FROM\s+|ALTER\s+TABLE\b[^\r\n;]*\bDROP\s+)')
    )
    Verify 'No psql shell/include metacommands in generated SQL' (
        -not [regex]::IsMatch($sqlText,'(?m)^\s*\\(?:!|i|ir|include)\b')
    )
    Write-Host ('Pending SQL SHA256: ' + (Get-FileHash $sqlPath -Algorithm SHA256).Hash)

    Write-Host '3) Start isolated temporary PostgreSQL 17 without network or ports' -ForegroundColor Cyan
    & docker info --format '{{.ServerVersion}}' *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Docker Desktop not running' }
    & docker image inspect 'postgres:17-alpine' --format '{{.Id}}' *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Local postgres:17-alpine image unavailable' }
    $secretBytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($secretBytes) } finally { $rng.Dispose() }
    $password = -join ($secretBytes | ForEach-Object { $_.ToString('x2') })
    $envPath = Join-Path $script:tmp 'scratch.env'
    [IO.File]::WriteAllLines($envPath,@(
        'POSTGRES_USER=ketest','POSTGRES_DB=ketest',('POSTGRES_PASSWORD='+$password)
    ),[Text.UTF8Encoding]::new($false))
    $runArgs = @(
        'run','--detach','--rm','--pull','never',
        '--name',$script:container,
        '--label','com.kayipesya.scope=pg35-upgrade-rehearsal',
        '--network','none',
        '--tmpfs','/var/lib/postgresql/data:rw,size=512m,mode=0700',
        '--env-file',$envPath,
        'postgres:17-alpine'
    )
    $created = & docker @runArgs 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('Scratch container startup failed: ' + ($created | Out-String)) }
    $script:started = $true
    Verify 'Isolated scratch container started' $true
    # postgres:17 entrypoint briefly starts a temporary postmaster during initdb.
    # /proc/1/comm becomes 'postgres' ONLY when the entrypoint has exec'd the
    # final server. Do not mistake the temporary initdb server for readiness.
    # PowerShell 5.1 + ErrorActionPreference=Stop treats native stderr as an
    # exception, so allow expected probe failures without aborting this loop.
    $ready = $false
    $stableProbes = 0
    for ($i=0; $i -lt 100; $i++) {
        $pidOneName = (& docker exec $script:container cat /proc/1/comm | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $pidOneName -eq 'postgres') {
            $savedPreference = $ErrorActionPreference
            try {
                $ErrorActionPreference = 'Continue'
                $probe = & docker exec $script:container psql -X -q -A -t -U ketest -d ketest -c 'SELECT 1;' 2>$null
                $probeExit = $LASTEXITCODE
            }
            finally { $ErrorActionPreference = $savedPreference }
            if ($probeExit -eq 0 -and ($probe | Out-String).Trim() -eq '1') {
                $stableProbes++
                if ($stableProbes -ge 2) { $ready = $true; break }
            }
            else { $stableProbes = 0 }
        }
        else { $stableProbes = 0 }
        Start-Sleep -Milliseconds 750
    }
    Verify 'Scratch PostgreSQL stable after final server startup' $ready

    Write-Host '4) Restore ORIGINAL BACKUP into scratch DB only' -ForegroundColor Cyan
    $copyTarget = $script:container + ':/tmp/backup.dump'
    & docker cp $BackupPath $copyTarget | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot copy backup into scratch container' }
    & docker exec $script:container pg_restore -U ketest -d ketest --exit-on-error --single-transaction --no-owner --no-acl /tmp/backup.dump | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Backup restore failed in scratch container' }
    Verify 'Backup restored into scratch DB' $true

    $oldHistory = @(Get-PgMigrationHistory)
    Write-Host ('Restored backup migration count: ' + $oldHistory.Count) -ForegroundColor Cyan
    foreach ($migrationId in $oldHistory) {
        Write-Host ('  ' + $migrationId) -ForegroundColor Cyan
    }
    Verify 'Backup contains exactly the expected four original migrations' (
        $oldHistory.Count -eq 4 -and
        (($oldHistory -join '|') -ceq (($script:expectedIds[0..3] | Sort-Object) -join '|'))
    )
    $originalCounts = @{}
    $originalHashes = @{}
    foreach ($table in @('Users','Reports','OwnershipClaims')) {
        $originalCounts[$table] = PgCount ('SELECT count(*) FROM public."' + $table + '";')
        $originalHashes[$table] = Fingerprint $table
    }
    Write-Host ('Restored counts: Users=' + $originalCounts.Users + ', Reports=' +
        $originalCounts.Reports + ', OwnershipClaims=' + $originalCounts.OwnershipClaims)
    Verify 'Backup matches read-only inventory (4 users, 5 reports, 2 claims)' (
        $originalCounts.Users -eq 4 -and $originalCounts.Reports -eq 5 -and
        $originalCounts.OwnershipClaims -eq 2
    )
    Verify 'Report coordinate columns absent before migration' (
        (PgCount "SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND table_name='Reports' AND column_name IN ('Latitude','Longitude');") -eq 0
    )

    Write-Host '5) Apply pending SEVEN migrations to disposable restored copy' -ForegroundColor Cyan
    $sqlTarget = $script:container + ':/tmp/pending-7-handover.sql'
    & docker cp $sqlPath $sqlTarget | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot copy SQL into scratch container' }
    & docker exec $script:container psql -X -q -v ON_ERROR_STOP=1 -U ketest -d ketest -f /tmp/pending-7-handover.sql | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Pending migration SQL failed on scratch DB' }
    Verify 'Seven pending migrations applied to scratch copy' $true

    $newHistory = @(Get-PgMigrationHistory)
    Verify 'Migration history contains expected eleven IDs, in order' (
        $newHistory.Count -eq 11 -and
        (($newHistory -join '|') -ceq (($script:expectedIds | Sort-Object) -join '|'))
    )
    foreach ($table in @('ClaimMessages','PickupLocations','PickupLocationStaff',
        'PickupLocationAuditLogs','PickupConversations','PickupConversationMessages')) {
        Verify ('New table ' + $table + ' exists') (
            (PgCount ("SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name='" + $table + "';")) -eq 1
        )
    }
    Verify 'UserNotifications table exists in upgraded PostgreSQL' (
        (PgCount "SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name='UserNotifications';") -eq 1
    )
    Verify 'UserNotifications contains required seven columns' (
        (PgCount "SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND table_name='UserNotifications' AND column_name IN ('Id','RecipientId','Kind','ResourceId','EventKey','CreatedAtUtc','ReadAtUtc');") -eq 7
    )
    Verify 'Notification feed is initially empty for pre-notification data' (
        (PgCount 'SELECT count(*) FROM public."UserNotifications";') -eq 0
    )
    Verify 'Unique notification deduplication index exists' (
        (PgCount "SELECT count(*) FROM pg_catalog.pg_indexes WHERE schemaname='public' AND tablename='UserNotifications' AND indexname='IX_UserNotifications_RecipientId_EventKey' AND indexdef ILIKE 'CREATE UNIQUE INDEX%';") -eq 1
    )
    Verify 'Notification recipient foreign key exists' (
        (PgCount "SELECT count(*) FROM pg_catalog.pg_constraint con JOIN pg_catalog.pg_class rel ON rel.oid=con.conrelid WHERE rel.relname='UserNotifications' AND con.contype='f';") -ge 1
    )
    Verify 'ClaimHandoverTokens table exists' (
        (PgCount "SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name='ClaimHandoverTokens';") -eq 1
    )
    Verify 'Token table has exactly six expected columns' (
        (PgCount "SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND table_name='ClaimHandoverTokens';") -eq 6 -and
        (PgCount "SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND table_name='ClaimHandoverTokens' AND column_name IN ('OwnershipClaimId','CodeSha256','IssuedAtUtc','ExpiresAtUtc','ConsumedAtUtc','ConsumedById');") -eq 6
    )
    Verify 'Digest column is required and limited to 64 characters' (
        (PgCount "SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND table_name='ClaimHandoverTokens' AND column_name='CodeSha256' AND is_nullable='NO' AND character_maximum_length=64;") -eq 1
    )
    Verify 'Claim-scoped primary key prevents duplicate token rows' (
        (PgCount "SELECT count(*) FROM information_schema.key_column_usage k JOIN information_schema.table_constraints c ON k.constraint_catalog=c.constraint_catalog AND k.constraint_schema=c.constraint_schema AND k.constraint_name=c.constraint_name AND k.table_name=c.table_name WHERE c.table_schema='public' AND c.table_name='ClaimHandoverTokens' AND c.constraint_type='PRIMARY KEY' AND k.column_name='OwnershipClaimId';") -eq 1
    )
    Verify 'Token foreign key points to OwnershipClaims and cascades on deletion' (
        (PgCount "SELECT count(*) FROM pg_catalog.pg_constraint c WHERE c.conrelid=to_regclass('public.""ClaimHandoverTokens""') AND c.confrelid=to_regclass('public.""OwnershipClaims""') AND c.contype='f' AND c.confdeltype='c';") -eq 1
    )
    Verify 'No handover tokens invented for existing claims' (
        (PgCount 'SELECT count(*) FROM public."ClaimHandoverTokens";') -eq 0
    )
    Verify 'Latitude and Longitude columns added to Reports' (
        (PgCount "SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND table_name='Reports' AND column_name IN ('Latitude','Longitude');") -eq 2
    )
    Verify 'Old reports have no invented map coordinates' (
        (PgCount 'SELECT count(*) FROM public."Reports" WHERE "Latitude" IS NOT NULL OR "Longitude" IS NOT NULL;') -eq 0
    )
    foreach ($table in @('Users','Reports','OwnershipClaims')) {
        Verify ($table + ' count unchanged') (
            (PgCount ('SELECT count(*) FROM public."' + $table + '";')) -eq $originalCounts[$table]
        )
        Verify ($table + ' original row data unchanged') (
            (Fingerprint $table) -ceq $originalHashes[$table]
        )
    }

    Write-Host '6) Idempotency: execute exact same pending SQL a second time' -ForegroundColor Cyan
    & docker exec $script:container psql -X -q -v ON_ERROR_STOP=1 -U ketest -d ketest -f /tmp/pending-7-handover.sql | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Idempotency check failed' }
    Verify 'Still exactly eleven migrations after second execution' (@(Get-PgMigrationHistory).Count -eq 11)
    foreach ($table in @('Users','Reports','OwnershipClaims')) {
        Verify ($table + ' unchanged after idempotency check') (
            (Fingerprint $table) -ceq $originalHashes[$table]
        )
    }
    Verify 'No handover tokens invented by repeated migration' (
        (PgCount 'SELECT count(*) FROM public."ClaimHandoverTokens";') -eq 0
    )
    Verify 'Original backup SHA256 unchanged' (
        (Get-FileHash -LiteralPath $BackupPath -Algorithm SHA256).Hash -ceq $backupSha
    )
    $after = @(& git -C $RepoRoot status --porcelain=v1 | Sort-Object)
    Verify 'Git worktree unchanged' (($before -join '|') -ceq ($after -join '|'))

    Write-Host ''
    Write-Host ('ADIM 35.4.4 BASARILI - ' + $script:checks + ' verified checks') -ForegroundColor Green
    Write-Host 'Scratch DB upgraded from 4 to 11 migrations; 4 users, 5 reports and 2 claims preserved.' -ForegroundColor Green
    Write-Host 'Real PostgreSQL was never connected to or modified.' -ForegroundColor Green
}
finally {
    if ($script:started -and $script:container -match '^ke-pg3544-[a-f0-9]{12}$') {
        & docker stop $script:container *> $null
        if ($LASTEXITCODE -ne 0) {
            Write-Host ('WARNING: scratch container may need manual removal: ' + $script:container) -ForegroundColor Yellow
        }
    }
    if (Test-Path -LiteralPath $script:tmp) {
        Remove-Item -LiteralPath $script:tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host 'Original backup retained. No commit/push, no real database migrations.' -ForegroundColor Cyan
}
