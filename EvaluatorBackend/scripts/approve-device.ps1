param(
    [Parameter(Mandatory)] [uri] $EvaluatorUrl,
    [Parameter(Mandatory)] [ValidatePattern('^[A-Fa-f0-9]{8}$')] [string] $Code,
    [Parameter(Mandatory)] [ValidatePattern('^[A-Za-z0-9_-]{1,64}$')] [string] $StudentId
)

$ErrorActionPreference = 'Stop'
if (!$EvaluatorUrl.IsAbsoluteUri -or $EvaluatorUrl.Scheme -ne 'https' -or
    $EvaluatorUrl.AbsolutePath -ne '/evaluate' -or $EvaluatorUrl.UserInfo -or
    $EvaluatorUrl.Query -or $EvaluatorUrl.Fragment) {
    throw 'Use the exact HTTPS evaluator URL ending in /evaluate.'
}
$secret = Read-Host 'Enter the evaluator operator token' -AsSecureString
try {
    $bearer = [System.Net.NetworkCredential]::new('', $secret).Password
    $parameters = @{
        Uri = [uri]::new($EvaluatorUrl, '/auth/device/approve')
        Method = 'Post'
        MaximumRedirection = 0
        TimeoutSec = 10
        Headers = @{Authorization = "Bearer $bearer"}
        ContentType = 'application/json'
        Body = @{code = $Code.ToUpperInvariant(); principal = $StudentId} | ConvertTo-Json -Compress
    }
    $response = Invoke-RestMethod @parameters
    if ($response.status -ne 'approved') { throw 'The device was not approved.' }
    Write-Output 'Device approved. Select Retry Evaluation in Unity.'
}
finally {
    $parameters = $bearer = $null
    $secret.Dispose()
}
