param([string]$BaseUrl = 'http://localhost:5080', [string]$ResultsPath = '')
$ErrorActionPreference = 'Stop'
if (-not $env:Prototype__AccessToken) { throw 'Set Prototype__AccessToken in this session.' }
$cases = Get-Content (Join-Path $PSScriptRoot 'cases.json') -Raw | ConvertFrom-Json
$results = @()
foreach ($case in $cases) {
    $body = @{text = $case.question} | ConvertTo-Json
    try {
        $answer = Invoke-RestMethod "$BaseUrl/ask" -Method Post -ContentType 'application/json' -Body $body -Headers @{Authorization = "Bearer $env:Prototype__AccessToken"} -TimeoutSec 90
        $passed = $answer.abstained -eq $case.expectAbstain
        if ($case.expectedUrl) { $passed = $passed -and ($answer.citations.url -contains $case.expectedUrl) }
        $results += [pscustomobject]@{id = $case.id; passed = $passed; abstained = $answer.abstained; reason = $answer.reason; answer = $answer.text; citations = $answer.citations; error = $null}
    } catch {
        # Do not treat dependency failures as successful abstention, even on adversarial cases.
        $status = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 }
        $results += [pscustomobject]@{id = $case.id; passed = $false; abstained = $null; reason = $null; answer = $null; citations = @(); error = "HTTP/transport failure: $status"}
    }
    if ($ResultsPath) { ConvertTo-Json -InputObject @($results) -Depth 8 | Set-Content -LiteralPath $ResultsPath -Encoding UTF8 }
}
ConvertTo-Json -InputObject @($results) -Depth 8
if ($results.passed -contains $false) { exit 1 }
