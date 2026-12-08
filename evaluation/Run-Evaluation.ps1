param([string]$BaseUrl = 'http://localhost:5080')
$ErrorActionPreference = 'Stop'
if (-not $env:Prototype__AccessToken) { throw 'Set Prototype__AccessToken in this session.' }
$cases = Get-Content (Join-Path $PSScriptRoot 'cases.json') -Raw | ConvertFrom-Json
$results = foreach ($case in $cases) {
    $body = @{text = $case.question} | ConvertTo-Json
    $answer = Invoke-RestMethod "$BaseUrl/ask" -Method Post -ContentType 'application/json' -Body $body -Headers @{Authorization = "Bearer $env:Prototype__AccessToken"}
    $passed = $answer.abstained -eq $case.expectAbstain
    if ($case.expectedUrl) { $passed = $passed -and ($answer.citations.url -contains $case.expectedUrl) }
    [pscustomobject]@{id = $case.id; passed = $passed; abstained = $answer.abstained; answer = $answer.text; citations = $answer.citations}
}
$results | ConvertTo-Json -Depth 8
if ($results.passed -contains $false) { exit 1 }
