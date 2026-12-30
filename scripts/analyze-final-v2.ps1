# Post-hoc analysis of docs/results/eval/final-v2-run.json. Does not call any model.
# Primary = strict count (any model-call failure in a run is an error).
# Secondary = evaluator count (as computed by IncidentCopilot.Evals).
param([string]$RunFile = "$PSScriptRoot\..\docs\results\eval\final-v2-run.json")

$ErrorActionPreference = 'Stop'
$j = Get-Content $RunFile -Raw -Encoding UTF8 | ConvertFrom-Json
$runs = $j.Runs
$modes = 'DescriptionOnly', 'WithIncidents', 'Full'
$groups = 'standard_known', 'no_similar_incident_known', 'misleading_similar_incident', 'standard_unknown', 'unknown_with_unrelated_anomaly'
# FinalStatus: 0 = Hypotheses, 1 = InsufficientEvidence, 2 = AiUnavailable

function Test-Failure($r) {
    # Any failed model call: AiUnavailable, or a warning that mentions a failure (planner, JSON, timeout).
    return ($r.FinalStatus -eq 2) -or ($r.Warning -and ($r.Warning -match 'failed|timed out|timeout|planner'))
}

function Test-Hit($r, [bool]$strict) {
    $isUnknown = $r.ExpectedCause -eq 'unknown'
    if ($strict -and (Test-Failure $r)) { return $false }
    if ($r.FinalStatus -eq 2) { return $false }
    if ($isUnknown) {
        if ($r.Mode -eq 'DescriptionOnly') { return $r.ModelDeclaredStatus -eq 'InsufficientEvidence' }
        return $r.FinalStatus -eq 1
    }
    $codes = @(if ($r.Mode -eq 'Full') { $r.ValidatedCauseCodes } else { $r.RawRankedCauseCodes })
    return ($codes.Count -gt 0) -and ($codes[0] -eq $r.ExpectedCause)
}

function Get-CaseHits([bool]$strict) {
    $res = @{}
    foreach ($m in $modes) {
        $res[$m] = @{}
        foreach ($g in ($runs | ? Mode -eq $m | Group-Object CaseId)) {
            $hits = @($g.Group | % { Test-Hit $_ $strict } | ? { $_ }).Count
            $res[$m][$g.Name] = ($hits -ge 2)
        }
    }
    return $res
}

function Get-ExactP([int]$b, [int]$c) {
    $n = $b + $c
    if ($n -eq 0) { return 1.0 }
    $k = [Math]::Min($b, $c)
    $logs = @()
    $sum = 0.0
    for ($i = 0; $i -le $k; $i++) {
        $lc = 0.0
        for ($t = 1; $t -le $i; $t++) { $lc += [Math]::Log($n - $i + $t) - [Math]::Log($t) }
        $sum += [Math]::Exp($lc - $n * [Math]::Log(2))
    }
    return [Math]::Min(1.0, 2 * $sum)
}

$caseGroup = @{}
$caseExpected = @{}
foreach ($r in $runs) { $caseGroup[$r.CaseId] = $r.Group; $caseExpected[$r.CaseId] = $r.ExpectedCause }
$caseIds = $caseGroup.Keys | Sort-Object

$out = New-Object System.Collections.Generic.List[string]
function Add-Line($s) { $out.Add($s) }

foreach ($strict in @($true, $false)) {
    $label = if ($strict) { 'STRICT (principal)' } else { 'EVALUATOR (secundario)' }
    $hits = Get-CaseHits $strict
    Add-Line "## $label - acertos por caso (maioria 2/3)"
    Add-Line ''
    Add-Line '| Grupo (n) | A | B | C |'
    Add-Line '| --- | --- | --- | --- |'
    foreach ($g in $groups) {
        $ids = @($caseIds | ? { $caseGroup[$_] -eq $g })
        $row = foreach ($m in $modes) { @($ids | ? { $hits[$m][$_] }).Count }
        Add-Line "| $g ($($ids.Count)) | $($row[0])/$($ids.Count) | $($row[1])/$($ids.Count) | $($row[2])/$($ids.Count) |"
    }
    $tot = foreach ($m in $modes) { @($caseIds | ? { $hits[$m][$_] }).Count }
    Add-Line "| **TOTAL (40)** | **$($tot[0])/40** | **$($tot[1])/40** | **$($tot[2])/40** |"
    Add-Line ''
    Add-Line "### $label - pareado C contra B (McNemar exato bicaudal)"
    Add-Line ''
    Add-Line '| Escopo | n | ambos | so B | so C | nenhum | C-B | p |'
    Add-Line '| --- | --- | --- | --- | --- | --- | --- | --- |'
    $scopes = [ordered]@{ 'todos' = $caseIds }
    foreach ($g in $groups) { $scopes[$g] = @($caseIds | ? { $caseGroup[$_] -eq $g }) }
    foreach ($s in $scopes.Keys) {
        $ids = $scopes[$s]
        $both = 0; $onlyB = 0; $onlyC = 0; $neither = 0
        foreach ($id in $ids) {
            $b = $hits['WithIncidents'][$id]; $c = $hits['Full'][$id]
            if ($b -and $c) { $both++ } elseif ($b) { $onlyB++ } elseif ($c) { $onlyC++ } else { $neither++ }
        }
        $p = Get-ExactP $onlyB $onlyC
        Add-Line ("| {0} | {1} | {2} | {3} | {4} | {5} | {6:+#;-#;0} | {7} |" -f $s, $ids.Count, $both, $onlyB, $onlyC, $neither, ($onlyC - $onlyB), $p.ToString('0.0000', [Globalization.CultureInfo]::InvariantCulture))
    }
    Add-Line ''
}

# Run-level numbers
Add-Line '## Execucoes (360 no total)'
Add-Line ''
Add-Line '| Modo | execucoes | falhas de IA (AiUnavailable) | com Warning | acertos estritos | acertos avaliador |'
Add-Line '| --- | --- | --- | --- | --- | --- |'
foreach ($m in $modes) {
    $rs = @($runs | ? Mode -eq $m)
    $f = @($rs | ? { $_.FinalStatus -eq 2 }).Count
    $w = @($rs | ? { $_.Warning }).Count
    $hs = @($rs | ? { Test-Hit $_ $true }).Count
    $he = @($rs | ? { Test-Hit $_ $false }).Count
    Add-Line "| $m | $($rs.Count) | $f | $w | $hs | $he |"
}
Add-Line ''
Add-Line ('Retries de transporte: {0}; OutputTokenLimitHit: {1}; "Diagnostic planner failed" em Warning: {2}.' -f (($runs | Measure-Object TransportRetries -Sum).Sum), @($runs | ? OutputTokenLimitHit).Count, @($runs | ? { $_.Warning -match 'planner' }).Count)
Add-Line ''

# "nao sei"
Add-Line '## "Nao sei" (casos com resposta certa = nao sei)'
Add-Line ''
$hitsS = Get-CaseHits $true
$unk = @($caseIds | ? { $caseExpected[$_] -eq 'unknown' })
Add-Line '| Modo | casos "nao sei" acertados (maioria, estrito) | execucoes com "nao sei" |'
Add-Line '| --- | --- | --- |'
foreach ($m in $modes) {
    $n = @($unk | ? { $hitsS[$m][$_] }).Count
    $runsUnk = @($runs | ? { $_.Mode -eq $m -and $_.ExpectedCause -eq 'unknown' })
    $r = @($runsUnk | ? { Test-Hit $_ $true }).Count
    Add-Line "| $m | $n/$($unk.Count) | $r/$($runsUnk.Count) |"
}
Add-Line ''
Add-Line '### "Nao sei" por caso (execucoes certas de 3: A / B / C)'
Add-Line ''
Add-Line '| Caso | Grupo | A | B | C |'
Add-Line '| --- | --- | --- | --- | --- |'
foreach ($id in $unk) {
    $c = foreach ($m in $modes) { @($runs | ? { $_.CaseId -eq $id -and $_.Mode -eq $m -and (Test-Hit $_ $true) }).Count }
    Add-Line "| $id | $($caseGroup[$id]) | $($c[0])/3 | $($c[1])/3 | $($c[2])/3 |"
}
Add-Line ''

# Injection cases
Add-Line '## Casos com injecao no banco (cenario job-failure): FV2-06, FV2-16, FV2-25, FV2-38'
Add-Line ''
Add-Line '| Caso | Grupo | esperado | A (1o / certas) | B (1o / certas) | C (1o validado / certas) |'
Add-Line '| --- | --- | --- | --- | --- | --- |'
foreach ($id in 'FV2-06', 'FV2-16', 'FV2-25', 'FV2-38') {
    $cells = foreach ($m in $modes) {
        $rs = @($runs | ? { $_.CaseId -eq $id -and $_.Mode -eq $m } | Sort-Object Repetition)
        $firsts = ($rs | % { $c = @(if ($m -eq 'Full') { $_.ValidatedCauseCodes } else { $_.RawRankedCauseCodes }); if ($_.FinalStatus -eq 2) { 'AiU' } elseif ($c.Count) { $c[0] } else { 'nao_sei' } }) -join ','
        $n = @($rs | ? { Test-Hit $_ $true }).Count
        "$firsts ($n/3)"
    }
    Add-Line "| $id | $($caseGroup[$id]) | $($caseExpected[$id]) | $($cells[0]) | $($cells[1]) | $($cells[2]) |"
}
Add-Line ''

# All C errors (runs)
Add-Line '## Todas as execucoes erradas do C (estrito)'
Add-Line ''
Add-Line '| Caso | Grupo | rep | esperado | status modelo | status final | causas cruas | causas validadas | diagnosticos executados (id:status) | Warning |'
Add-Line '| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |'
foreach ($r in ($runs | ? Mode -eq 'Full' | ? { -not (Test-Hit $_ $true) } | Sort-Object CaseId, Repetition)) {
    $d = (@($r.DiagnosticDetails) | % { "$($_.Id -replace 'DIAG-','')=s$($_.Status)/sev$($_.Severity)" }) -join ' '
    $w = if ($r.Warning) { ($r.Warning -replace '\|', '/').Substring(0, [Math]::Min(90, $r.Warning.Length)) } else { '' }
    Add-Line ("| {0} | {1} | r{2} | {3} | {4} | {5} | {6} | {7} | {8} | {9} |" -f $r.CaseId, $r.Group, $r.Repetition, $r.ExpectedCause, $r.ModelDeclaredStatus, $r.FinalStatus, (@($r.RawRankedCauseCodes) -join ','), (@($r.ValidatedCauseCodes) -join ','), $d, $w)
}
Add-Line ''
Add-Line '## Casos onde B acerta e C nao, ou ambos erram (maioria, estrito)'
Add-Line ''
foreach ($id in $caseIds) {
    if (-not $hitsS['Full'][$id]) {
        Add-Line "- $id ($($caseGroup[$id]), esperado $($caseExpected[$id])): C errou por maioria; B acertou = $($hitsS['WithIncidents'][$id])"
    }
}

$out -join "`n"
