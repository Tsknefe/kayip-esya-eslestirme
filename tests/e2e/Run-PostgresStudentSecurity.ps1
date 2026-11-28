param(
    [Parameter(Mandatory=$true)]
    [string]$RepoRoot
)

& {
    $ErrorActionPreference = 'Stop'

    Set-Location -LiteralPath $RepoRoot

    $root = $PWD.Path
    $name = 'ke-student-test-' + [guid]::NewGuid().ToString('N').Substring(0,12)
    $launcher = Join-Path $env:TEMP "$name.ps1"
    $created = $false

    $keys = @(
        'POSTGRES_PASSWORD',
        'ConnectionStrings__Postgres',
        'Database__ApplyPostgresMigrationsOnStartup',
        'KE_STUDENT_TEST_CONTAINER'
    )

    $previous = @{}

    foreach ($key in $keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable(
            $key,'Process'
        )
    }

    try {
        docker image inspect postgres:17-alpine *> $null

        if ($LASTEXITCODE -ne 0) {
            throw 'Local PostgreSQL image missing.'
        }

        $bytes = New-Object byte[] 32
        $rng = [Security.Cryptography.RandomNumberGenerator]::Create()

        try {
            $rng.GetBytes($bytes)
        }
        finally {
            $rng.Dispose()
        }

        $password = -join ($bytes | ForEach-Object {
            $_.ToString('x2')
        })

        $env:POSTGRES_PASSWORD = $password
        $env:KE_STUDENT_TEST_CONTAINER = $name

        docker run --detach --pull never `
            --name $name `
            --publish '127.0.0.1::5432' `
            --tmpfs '/var/lib/postgresql/data:rw,size=512m,mode=0700' `
            --env POSTGRES_PASSWORD `
            --env POSTGRES_DB=student_synthetic `
            postgres:17-alpine | Out-Null

        if ($LASTEXITCODE -ne 0) {
            throw 'Temporary PostgreSQL startup failed.'
        }

        $created = $true

        $mapped = (docker port $name 5432/tcp | Out-String).Trim()

        if ($mapped -notmatch '^127[.]0[.]0[.]1:([0-9]+)$') {
            throw 'Unsafe PostgreSQL port mapping.'
        }

        $port = [int]$Matches[1]

        if ($port -lt 1024 -or $port -in @(5432,5433,5434)) {
            throw 'Unsafe test port.'
        }

        $ready = $false

        for ($i = 0; $i -lt 120; $i++) {
            docker exec $name pg_isready `
                -h 127.0.0.1 `
                -U postgres `
                -d student_synthetic *> $null

            if ($LASTEXITCODE -eq 0) {
                $ready = $true
                break
            }

            Start-Sleep -Milliseconds 500
        }

        if (-not $ready) {
            throw 'PostgreSQL not ready.'
        }

        $env:ConnectionStrings__Postgres = "Host=127.0.0.1;Port=$port;Database=student_synthetic;Username=postgres;Password=$password"

        $env:Database__ApplyPostgresMigrationsOnStartup = 'true'

        $source = [IO.File]::ReadAllText(
            (Resolve-Path 'tests/e2e/Run-StudentProvisioningSmoke.ps1').Path
        ).Replace("`r`n","`n")

        $old = "'Database__Provider' = 'Sqlite'"

        if ([regex]::Matches(
            $source,[regex]::Escape($old)
        ).Count -ne 1) {
            throw 'Unexpected database provider.'
        }

        $source = $source.Replace(
            $old,
            "'Database__Provider' = 'Postgres'"
        )

        $start = $source.IndexOf('    $dbPath = Join-Path')
        $end = $source.IndexOf('    $admin = Post-Json')

        if ($start -lt 0 -or $end -le $start) {
            throw 'Unexpected admin preparation block.'
        }

        $original = $source.Substring($start,$end-$start)

        if (-not $original.Contains('import sqlite3') -or
            -not $original.Contains('Disposable database missing.')) {
            throw 'Unexpected SQLite preparation code.'
        }

        $replacement = @'
    $container = $env:KE_STUDENT_TEST_CONTAINER

    if ($container -notmatch '^ke-student-test-[a-f0-9]{12}$') {
        throw 'Unsafe test container.'
    }

    $sql = 'SELECT COUNT(*) FROM "Users";'

    $before = ($sql | docker exec -i $container psql `
        -X -q -A -t -U postgres -d student_synthetic `
        -v ON_ERROR_STOP=1 | Out-String).Trim()

    if ($LASTEXITCODE -ne 0 -or $before -ne '2') {
        throw 'Unexpected synthetic user count.'
    }

    $guidValue = ([guid]$adminId).ToString('D')

    $sql = 'WITH changed AS (UPDATE "Users" SET "Id" = ''{0}''::uuid WHERE "Email" = ''admin@example.test'' RETURNING 1) SELECT COUNT(*) FROM changed;' -f $guidValue

    $updated = ($sql | docker exec -i $container psql `
        -X -q -A -t -U postgres -d student_synthetic `
        -v ON_ERROR_STOP=1 | Out-String).Trim()

    if ($LASTEXITCODE -ne 0 -or $updated -ne '1') {
        throw 'Synthetic PostgreSQL admin preparation failed.'
    }

    Write-Host '[OK] PostgreSQL synthetic admin prepared' -ForegroundColor Green

'@

        $source = $source.Substring(0,$start) +
            $replacement + "`n" +
            $source.Substring($end)

        $source = $source.Replace(
            'disposable SQLite database',
            'disposable PostgreSQL database'
        )

        [IO.File]::WriteAllText(
            $launcher,$source,[Text.UTF8Encoding]::new($false)
        )

        powershell.exe -NoProfile -ExecutionPolicy Bypass `
            -File $launcher `
            -RepoRoot $root

        if ($LASTEXITCODE -ne 0) {
            throw 'PostgreSQL student security test failed.'
        }

        $sql = 'SELECT COUNT(*) FROM "Users" WHERE "StudentNumber" IS NOT NULL;'

        $count = ($sql | docker exec -i $name psql `
            -X -q -A -t -U postgres -d student_synthetic `
            -v ON_ERROR_STOP=1 | Out-String).Trim()

        if ($LASTEXITCODE -ne 0 -or $count -ne '1') {
            throw 'PostgreSQL student persistence check failed.'
        }

        Write-Host '[OK] Exactly one student persisted' -ForegroundColor Green

        $sql = 'SELECT COUNT(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" = ''20261128135100_PostgresStudentNumber'';'

        $migration = ($sql | docker exec -i $name psql `
            -X -q -A -t -U postgres -d student_synthetic `
            -v ON_ERROR_STOP=1 | Out-String).Trim()

        if ($LASTEXITCODE -ne 0 -or $migration -ne '1') {
            throw 'Student migration verification failed.'
        }

        Write-Host '[OK] PostgreSQL student migration verified' -ForegroundColor Green

        Write-Host 'POSTGRES STUDENT SECURITY PASSED' -ForegroundColor Green
    }
    finally {
        foreach ($key in $keys) {
            [Environment]::SetEnvironmentVariable(
                $key,$previous[$key],'Process'
            )
        }

        if (Test-Path $launcher) {
            Remove-Item -LiteralPath $launcher
        }

        if ($created) {
            docker rm -f $name | Out-Null

            if ($LASTEXITCODE -ne 0) {
                throw 'Temporary container cleanup failed.'
            }
        }
    }

    Write-Host 'ISOLATED TEST CLEANUP COMPLETED' -ForegroundColor Green
}