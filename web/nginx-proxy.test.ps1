param(
    [string] $Image = "identity-proxy-verification:local"
)

$ErrorActionPreference = 'Stop'
$templateFile = [System.IO.Path]::GetTempFileName()
$envFile = [System.IO.Path]::GetTempFileName()
$container = $null

try {
    $template = (Get-Content -Raw (Join-Path $PSScriptRoot 'nginx.conf.template')).Replace(
        'proxy_pass https://', 'proxy_pass http://')
    $backend = @'

server {
    listen 8081;
    default_type text/plain;
    location / {
        return 200 "$http_x_forwarded_for|$remote_addr|$http_x_forwarded_proto";
    }
}
'@
    Set-Content -LiteralPath $templateFile -Value ($template + $backend) -NoNewline
    Set-Content -LiteralPath $envFile -Value 'API_FORWARDED_FOR_HEADER=""'
    if (!$IsWindows) {
        [System.IO.File]::SetUnixFileMode($templateFile, (
            [System.IO.UnixFileMode]::UserRead -bor [System.IO.UnixFileMode]::UserWrite -bor
            [System.IO.UnixFileMode]::GroupRead -bor [System.IO.UnixFileMode]::OtherRead))
    }

    foreach ($mode in @('standard', 'container-apps')) {
        $arguments = @(
            'run', '--detach',
            '--publish', '127.0.0.1::8080',
            '--mount', "type=bind,source=$templateFile,target=/etc/nginx/templates/default.conf.template,readonly",
            '--env', 'API_UPSTREAM=127.0.0.1:8081'
        )
        if ($mode -eq 'container-apps') {
            $arguments += @('--env-file', $envFile)
        }
        $container = docker @arguments $Image
        if ($LASTEXITCODE -ne 0 -or -not $container) {
            throw "Could not start the $mode proxy test container."
        }

        try {
            $binding = docker port $container '8080/tcp'
            if ($LASTEXITCODE -ne 0 -or $binding -notmatch ':(\d+)$') {
                docker logs $container
                throw "Could not find the $mode proxy test port."
            }
            $uri = "http://127.0.0.1:$($Matches[1])/v1/probe"
            $response = $null
            $lastError = $null
            for ($attempt = 0; $attempt -lt 20; $attempt++) {
                try {
                    $response = Invoke-WebRequest -Uri $uri -NoProxy -TimeoutSec 2 -Headers @{
                        'X-Forwarded-For' = '192.0.2.123'
                        'X-Forwarded-Proto' = 'http'
                    }
                    break
                } catch {
                    $lastError = $_
                    Start-Sleep -Milliseconds 500
                }
            }
            if (-not $response) {
                docker logs $container
                throw "The $mode proxy did not become ready: $lastError"
            }
            $parts = $response.Content -split '\|'
            if ($parts.Length -ne 3 -or $parts[2] -ne 'https') {
                throw "The $mode proxy returned unexpected forwarded headers."
            }
            if ($mode -eq 'standard') {
                [System.Net.IPAddress] $forwardedAddress = $null
                if (![System.Net.IPAddress]::TryParse($parts[0], [ref] $forwardedAddress) -or
                    $forwardedAddress.Equals([System.Net.IPAddress]::Parse('192.0.2.123'))) {
                    throw 'The standard proxy did not replace the supplied forwarded address with one IP address.'
                }
            }
            if ($mode -eq 'container-apps' -and $parts[0] -ne '') {
                throw 'The Container Apps proxy did not omit the forwarded address.'
            }
            Write-Output "$mode proxy behavior verified."
        } finally {
            docker rm --force $container | Out-Null
            if ($LASTEXITCODE -ne 0) {
                throw "Could not remove the $mode proxy test container."
            }
            $container = $null
        }
    }
} finally {
    if ($container) {
        docker rm --force $container | Out-Null
    }
    Remove-Item -LiteralPath $templateFile, $envFile -Force
}
