param([Parameter(Mandatory=$true)][string]$Root, [string]$OutputDirectory = "results")
$ErrorActionPreference = "Stop"
$Root = (Resolve-Path $Root).Path
$exe = Join-Path $Root "app\HitConfirm.exe"
$cases = Join-Path $Root "inputs"
$out = Join-Path $Root $OutputDirectory
New-Item -ItemType Directory -Path $out -ErrorAction Stop | Out-Null
$records = @()
$fingerprints = [ordered]@{}
Add-Type -Name ProcessArch -Namespace HitConfirm -MemberDefinition '[DllImport("kernel32.dll")] public static extern bool IsWow64Process2(System.IntPtr process, out ushort machine, out ushort native);'

function Run-Game([string]$Name, [string[]]$Options) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $exe
    $info.Arguments = ($Options | ForEach-Object { '"' + $_.Replace('"','\"') + '"' }) -join ' '
    $info.WorkingDirectory = (Split-Path $exe)
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($info)
    [UInt16]$machine = 0
    [UInt16]$native = 0
    if (![HitConfirm.ProcessArch]::IsWow64Process2($p.Handle, [ref]$machine, [ref]$native)) { throw "$Name process architecture unavailable" }
    $stdout = $p.StandardOutput.ReadToEndAsync()
    $stderr = $p.StandardError.ReadToEndAsync()
    if (!$p.WaitForExit(60000)) { throw "$Name timed out, process $($p.Id)" }
    $log = $stdout.Result + $stderr.Result
    [IO.File]::WriteAllText((Join-Path $out "$Name.log"), $log)
    $diagnostics = @([regex]::Matches($log, '(?m)^ERROR:[^\r\n]*(?:\r?\n\s+at: [^\r\n]*)?') | ForEach-Object { $_.Value })
    if ($p.ExitCode -ne 0) { throw "$Name exited with $($p.ExitCode). See $Name.log" }
    foreach ($message in $diagnostics) {
        $swapChain = $message -match '(?s)ERR_CANT_CREATE.*at: swap_chain_resize \(drivers/d3d12/'
        $teardown = $message -match '(?s)^ERROR: Pages in use exist at exit in PagedAllocator:.*at: ~PagedAllocator'
        if ($Name -ne "embedded-gpu" -or !($swapChain -or $teardown)) { throw "$Name reported an error. See $Name.log" }
    }
    return @{"case"=$Name; "exit_code"=$p.ExitCode; "process_id"=$p.Id; "process_machine"=$machine; "native_machine"=$native;
             "error_diagnostics"=@($diagnostics | Group-Object | ForEach-Object { @{count=$_.Count; message=$_.Name} })}
}

$manifest = Get-Content -Raw (Join-Path $cases "manifest.json") | ConvertFrom-Json
foreach ($name in $manifest.cases) {
    $dir = Join-Path $cases $name
    $game = Join-Path $dir "game"
    $files = [ordered]@{}
    foreach ($f in Get-ChildItem -LiteralPath $game -Recurse -File) {
        $key = $f.FullName.Substring($game.Length + 1).Replace('\','/')
        $files[$key] = (Get-FileHash -LiteralPath $f.FullName).Hash.ToLowerInvariant()
    }
    $fingerprints[$name] = @{files=$files; tape=(Get-FileHash -LiteralPath (Join-Path $dir "input.json")).Hash.ToLowerInvariant()}
    $trace = Join-Path $out "$name.json"
    $detail = Join-Path $out "$name-detail.json"
    $options = @("--headless","--fixed-fps","60","--","--preset","hit-confirm","--root",(Join-Path $dir "game"),
                 "--p1","chars/hit-confirm/fighter.def","--p2","chars/hit-confirm/fighter.def","--stage","stages/hit-confirm.def",
                 "--fight","reference/fight.def","--config","reference/config.ini","--input",(Join-Path $dir "input.json"),
                 "--trace",$trace,"--details",$detail)
    $records += Run-Game $name $options
}
# Run the export's default scene with its embedded fighter and its real renderer.
$gpu = Join-Path $Root ($OutputDirectory + "-movie")
New-Item -ItemType Directory -Path $gpu | Out-Null
$options = @("--rendering-method","mobile","--rendering-driver","d3d12","--fixed-fps","60",
             "--write-movie",(Join-Path $gpu "confirm.png"),"--","--input",(Join-Path $cases "hit-8\input.json"),
             "--trace",(Join-Path $out "embedded-gpu.json"),"--details",(Join-Path $out "embedded-gpu-detail.json"))
$records += Run-Game "embedded-gpu" $options
Copy-Item (Join-Path $gpu "confirm00000009.png") (Join-Path $out "special-frame.png")
$options = @("--headless","--fixed-fps","120","--","--replay",(Join-Path $cases "keyboard.replay.json"),
             "--trace",(Join-Path $out "keyboard-replay.json"),"--details",(Join-Path $out "keyboard-replay-detail.json"))
$records += Run-Game "keyboard-replay" $options
$stream = [IO.File]::OpenRead($exe)
$reader = New-Object IO.BinaryReader $stream
try {
    $stream.Position=60
    $stream.Position=$reader.ReadInt32()+4
    $machine = '0x{0:X4}' -f $reader.ReadUInt16()
} finally { $reader.Dispose() }
$info = @{os=[Environment]::OSVersion.VersionString; os_64bit=[Environment]::Is64BitOperatingSystem; pe_machine=$machine;
          exe_sha256=(Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant(); runs=$records}
[IO.File]::WriteAllText((Join-Path $out "processes.json"),($info | ConvertTo-Json -Depth 6))
[IO.File]::WriteAllText((Join-Path $out "native-fixture-hashes.json"),($fingerprints | ConvertTo-Json -Depth 5 -Compress))
Compress-Archive -Path (Join-Path $out "*") -DestinationPath (Join-Path $Root ($OutputDirectory + ".zip"))
