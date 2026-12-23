param(
    [Parameter(Mandatory)][string] $Godot,
    [Parameter(Mandatory)][string] $Template,
    [Parameter(Mandatory)][string] $Output
)
$ErrorActionPreference = 'Stop'
$Godot = (Resolve-Path -LiteralPath $Godot).Path
$Template = (Resolve-Path -LiteralPath $Template).Path.Replace('\','/')
$dotnet = (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
if (-not $IsWindows -or (Test-Path -LiteralPath $Output)) { throw 'Use Windows and a new directory' }
$inventory = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'sha256.json') | ConvertFrom-Json -AsHashtable
foreach ($item in $inventory.GetEnumerator()) {
    if ((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $item.Key)).Hash -ine $item.Value) {
        throw "Transfer mismatch $($item.Key)"
    }
}
$Output = (New-Item -ItemType Directory -Path $Output).FullName
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$env:DOTNET_CLI_HOME = Join-Path $Output 'cli'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $Output 'http'
$env:NUGET_CERT_REVOCATION_MODE = 'offline'
$env:NuGetAudit = 'false'
$env:UseSharedCompilation = 'false'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_ROOT = Split-Path $dotnet
$env:MSBUILDDISABLENODEREUSE = '1'
$env:RuntimeFrameworkVersion = '8.0.34'
function Invoke-OfflineTool([string] $Program, [string[]] $Arguments) {
    # The Windows Godot GUI executable can return control to PowerShell before export completes.
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $Program
    $start.WorkingDirectory = (Get-Location).ProviderPath
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $child = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $child.StandardOutput.ReadToEndAsync()
        $stderr = $child.StandardError.ReadToEndAsync()
        $child.WaitForExit()
        $log = $stdout.GetAwaiter().GetResult() + "`n" + $stderr.GetAwaiter().GetResult()
        Write-Output $log
        if ($child.ExitCode -ne 0) { throw "$Program failed with $($child.ExitCode)" }
        if ($log -match '(?im)^\s*(?:SCRIPT\s+)?ERROR\s*:|\berror\s+[A-Z]+\d+\s*:|Cannot find the dotnet executable') {
            throw "$Program reported an error despite exit code 0"
        }
    } finally { $child.Dispose() }
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'feed') -Destination $Output -Recurse
'{"sdk":{"version":"8.0.428","rollForward":"disable"}}' | Set-Content (Join-Path $Output 'global.json') -Encoding utf8
foreach ($role in 'duel','sprint') {
    $name = if ($role -eq 'duel') {'PackagedDuel'} else {'PackagedSprint'}
    $base = Join-Path $Output $role
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $role) -Destination $base -Recurse
    $project = Join-Path $base 'project'
    $export = (New-Item -ItemType Directory -Path (Join-Path $base 'windows-x64')).FullName
    $env:NUGET_PACKAGES = Join-Path $base 'packages'
    $env:RestoreConfigFile = Join-Path $project 'NuGet.Config'
    Push-Location -LiteralPath $project
    try {
        Invoke-OfflineTool $dotnet @('restore',"$name.csproj",'--locked-mode','--no-cache')
        Invoke-OfflineTool $dotnet @('new','sln','-n',$name,'--no-update-check')
        Invoke-OfflineTool $dotnet @('sln',"$name.sln",'add',"$name.csproj")
        Invoke-OfflineTool $dotnet @('build',"$name.csproj",'--no-restore','-c','Debug')
        'res://native/audio_ducking/ikemen_sfx.gdextension' | Set-Content '.godot/extension_list.cfg' -Encoding utf8
        $cfg = Get-Content 'export_presets.cfg' -Raw
        $cfg.Replace('[preset.0.options]', "[preset.0.options]`ncustom_template/release=`"$Template`"") | Set-Content 'export_presets.cfg' -Encoding utf8
        $editor = @('--headless','--audio-driver','Dummy','--path',$project)
        Invoke-OfflineTool $Godot ($editor + @('--editor','--import'))
        Invoke-OfflineTool $Godot ($editor + @('--export-release','Windows Desktop',(Join-Path $export "$name.exe")))
        foreach ($file in "$name.exe","$name.dll","$name.runtimeconfig.json",'ikemen_sfx.dll','Ikemen.Core.dll','Ikemen.Godot.dll') {
            $hits = @(Get-ChildItem -LiteralPath $export -File -Filter $file -Recurse)
            if ($hits.Count -ne 1 -or $hits[0].Length -le 0) { throw "Export missing $file" }
        }
        Copy-Item -Path (Join-Path $base 'content/*') -Destination $export -Recurse
        Copy-Item -Path 'native/audio_ducking/*-NOTICES.txt' -Destination $export
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'notices') -Destination $export -Recurse
    } finally { Pop-Location }
}
