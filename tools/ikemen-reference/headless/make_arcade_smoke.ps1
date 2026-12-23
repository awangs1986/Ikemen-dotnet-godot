param([Parameter(Mandatory = $true)][string]$Output)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Output) { throw "Scenario already exists: $Output" }
$inputTape = @(for ($tick = 10; $tick -lt 2250; $tick += 40) {
    [ordered]@{ domain = 'ui'; tick = $tick; players = @(16, 0) }
    [ordered]@{ domain = 'ui'; tick = $tick + 20; players = @(1024, 0) }
})
$scene = [ordered]@{
    schema = 1
    id = 'arcade-menu-smoke-confirm'
    entry = 'game'
    seed = 1729
    arguments = @('-windowed', '-nojoy')
    input = $inputTape
    limits = [ordered]@{ battle = 10000; ui = 2300 }
    stop = [ordered]@{ domain = 'ui'; event = 'title-return' }
}
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Output), ($scene | ConvertTo-Json -Depth 7 -Compress))
