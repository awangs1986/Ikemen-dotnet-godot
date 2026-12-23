param(
    [Parameter(Mandatory = $true)][string]$Trace,
    [string]$RepeatTrace
)
$ErrorActionPreference = 'Stop'
if ($RepeatTrace -and (Get-FileHash -LiteralPath $Trace).Hash -ne (Get-FileHash -LiteralPath $RepeatTrace).Hash) {
    throw 'Repeated captures differed.'
}
$traceData = Get-Content -LiteralPath $Trace -Raw | ConvertFrom-Json
if ($traceData.schema -ne 1 -or $traceData.completion -ne 'complete') { throw 'Capture incomplete.' }
$rows = @($traceData.observations | Where-Object { $_.domain -eq 'battle' -and $_.phase -eq 'end' })
$boxes = @($traceData.observations | Where-Object { $_.domain -eq 'battle' -and $_.phase -eq 'collision' })
if ($rows.Count -ne 18 -or $boxes.Count -ne 18) { throw "Expected 18 end and collision observations, got $($rows.Count) and $($boxes.Count)." }
for ($i = 0; $i -lt $rows.Count; $i++) {
    $row = $rows[$i]
    $buttons = if ($i -ge 6 -and $i -lt 14) { 8 } else { 0 }
    if ($row.tick -ne $i -or $row.values.engine_tick -ne ($i + 4) -or
        $row.values.input[0] -ne $buttons -or $row.values.input[1] -ne 0) {
        throw "Unexpected clock or input at frame $i."
    }
}
# Values measured independently in the pinned walk trace under evidence/walk.json.
foreach ($sample in @(@(5, 0, -60), @(6, 20, -57.25), @(13, 20, -38), @(14, 0, -38))) {
    $fighter = $rows[$sample[0]].values.players[0]
    if ($fighter.state -ne $sample[1] -or $fighter.position[0] -ne $sample[2]) { throw "Walk diverged at frame $($sample[0])." }
}
'18 input ticks and collision observations, plus four state and position checkpoints, passed.'
