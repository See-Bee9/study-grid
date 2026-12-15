<#
.SYNOPSIS
    Builds Eagle Quest on this PC and ships it to the shared DigitalOcean droplet over SCP.

.DESCRIPTION
    Publishes the .NET API self-contained for linux-x64 (no .NET runtime needed on the droplet) and
    builds the Next.js frontend as a standalone bundle. Both go up in one archive, are unpacked into
    /opt/study-grid/releases/<name> by deploy/droplet/activate.sh, and are switched in only if the
    health checks pass; otherwise the previous release comes back.

    Mirrors family-dashboard's deploy-droplet.ps1 and uses the same SSH host alias.

.EXAMPLE
    ./scripts/deploy-droplet.ps1 -Provision    # first run: user, folders, Node, services, nginx site, HTTPS

.EXAMPLE
    ./scripts/deploy-droplet.ps1               # normal deploy
#>
[CmdletBinding()]
param(
    [string]$HostAlias = 'do-droplet',
    [switch]$Provision,
    # Before DNS points at the droplet, pass http://<droplet ip> or skip with -NoPublicCheck.
    [string]$PublicUrl = 'https://www.jmsgameguides.net',
    [switch]$NoPublicCheck
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$RemoteStaging = '/root/study-grid-deploy'

function Invoke-Native {
    param([string]$Description, [scriptblock]$Command)
    Write-Host "==> $Description"
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$Description failed (exit $LASTEXITCODE)." }
}

$Root = (Resolve-Path (git -C $PSScriptRoot rev-parse --show-toplevel)).Path
$sha = git -C $Root rev-parse --short HEAD
$dirty = if (git -C $Root status --porcelain) { '-dirty' } else { '' }
$Release = '{0}-{1}{2}' -f (Get-Date -AsUTC -Format 'yyyyMMdd-HHmmss'), $sha, $dirty
$Out = Join-Path $Root 'out/release'
$Archive = Join-Path $Root "out/study-grid-$Release.tar.gz"

if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory -Path $Out | Out-Null

# ---- API ----
Invoke-Native 'Publish API (linux-x64, self-contained)' {
    dotnet publish (Join-Path $Root 'backend/StudyGrid.Api/StudyGrid.Api.csproj') -c Release -r linux-x64 --self-contained true -o (Join-Path $Out 'api') --nologo
}

# ---- Web ----
$web = Join-Path $Root 'frontend'
if (-not (Test-Path (Join-Path $web 'node_modules'))) { Invoke-Native 'npm ci' { npm --prefix $web ci } }
# Process env wins over .env.local, so the browser talks to /hubs/game on the same domain.
$env:NEXT_PUBLIC_HUB_URL = '/hubs/game'
try { Invoke-Native 'Build frontend' { npm --prefix $web run build } }
finally { Remove-Item Env:NEXT_PUBLIC_HUB_URL }
$webOut = Join-Path $Out 'web'
Copy-Item (Join-Path $web '.next/standalone') $webOut -Recurse
Copy-Item (Join-Path $web '.next/static') (Join-Path $webOut '.next/static') -Recurse
Copy-Item (Join-Path $web 'public') (Join-Path $webOut 'public') -Recurse
# Local env files must never reach the droplet; it has /etc/study-grid/web.env.
Get-ChildItem $webOut -Filter '.env*' -Force | Remove-Item -Force

Invoke-Native 'Archive release' { tar -czf $Archive -C $Out . }

# ---- Ship ----
$files = @($Archive, (Join-Path $Root 'deploy/droplet/activate.sh'))
if ($Provision) { $files += Get-ChildItem (Join-Path $Root 'deploy/droplet') -File | ForEach-Object FullName }
Invoke-Native 'Prepare remote staging' { ssh $HostAlias "mkdir -p $RemoteStaging" }
Invoke-Native 'Upload with scp' { scp -q @files "${HostAlias}:$RemoteStaging/" }
# Every uploaded text file, not only *.sh: logrotate refuses a file with Windows line endings.
Invoke-Native 'Normalise line endings' { ssh $HostAlias "find $RemoteStaging -maxdepth 1 -type f ! -name '*.tar.gz' -exec sed -i 's/\r$//' {} +" }
if ($Provision) { Invoke-Native 'Provision droplet' { ssh $HostAlias "bash $RemoteStaging/provision.sh" } }
Invoke-Native "Activate $Release" { ssh $HostAlias "bash $RemoteStaging/activate.sh $RemoteStaging/$(Split-Path $Archive -Leaf) $Release" }

if (-not $NoPublicCheck) {
    Invoke-Native "Public health check ($PublicUrl)" { curl.exe -fsS "$PublicUrl/terms" -o NUL }
}
Write-Host "Deployed $Release."
