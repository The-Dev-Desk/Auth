param(
    [string] $Image = "identity-proxy-verification:local"
)

$ErrorActionPreference = 'Stop'
$templateFile = [System.IO.Path]::GetTempFileName()
$envFile = [System.IO.Path]::GetTempFileName()
$container = $null
$server = $null
$network = $null
$certificateDirectory = $null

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

    $certificateDirectory = Join-Path ([System.IO.Path]::GetTempPath()) ("identity-proxy-" + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $certificateDirectory
    $key = [System.Security.Cryptography.RSA]::Create(2048)
    try {
        $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
            'CN=api.test', $key, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $names = [System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
        $names.AddDnsName('api.test')
        $request.CertificateExtensions.Add($names.Build())
        $request.CertificateExtensions.Add(
            [System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($true, $false, 0, $true))
        $usage = [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature -bor
            [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyCertSign
        $request.CertificateExtensions.Add(
            [System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new($usage, $true))
        $certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-5), [DateTimeOffset]::UtcNow.AddHours(1))
        try {
            [System.IO.File]::WriteAllText((Join-Path $certificateDirectory 'certificate.pem'), $certificate.ExportCertificatePem())
            [System.IO.File]::WriteAllText((Join-Path $certificateDirectory 'key.pem'), $key.ExportPkcs8PrivateKeyPem())
        } finally {
            $certificate.Dispose()
        }
    } finally {
        $key.Dispose()
    }

    if (!$IsWindows) {
        [System.IO.File]::SetUnixFileMode($certificateDirectory, [System.IO.UnixFileMode]::UserRead -bor
            [System.IO.UnixFileMode]::UserWrite -bor [System.IO.UnixFileMode]::UserExecute -bor
            [System.IO.UnixFileMode]::GroupRead -bor [System.IO.UnixFileMode]::GroupExecute -bor
            [System.IO.UnixFileMode]::OtherRead -bor [System.IO.UnixFileMode]::OtherExecute)
        foreach ($file in @('certificate.pem', 'key.pem')) {
            [System.IO.File]::SetUnixFileMode((Join-Path $certificateDirectory $file),
                [System.IO.UnixFileMode]::UserRead -bor [System.IO.UnixFileMode]::UserWrite -bor
                [System.IO.UnixFileMode]::GroupRead -bor [System.IO.UnixFileMode]::OtherRead)
        }
    }

    $networkName = "identity-proxy-test-$([guid]::NewGuid().ToString('N'))"
    $network = docker network create $networkName
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the TLS test network.' }
    $serverScript = 'const fs=require("fs"),https=require("https");https.createServer({cert:fs.readFileSync("/certs/certificate.pem"),key:fs.readFileSync("/certs/key.pem")},(req,res)=>{res.setHeader("content-type","text/plain");res.end("verified-tls")}).listen(8443,"0.0.0.0");'
    $server = docker run --detach --network $networkName --network-alias api.test --network-alias wrong.test `
        --mount "type=bind,source=$certificateDirectory,target=/certs,readonly" `
        --entrypoint node node:24-alpine -e $serverScript
    if ($LASTEXITCODE -ne 0 -or -not $server) { throw 'Could not start the TLS test backend.' }

    foreach ($case in @(
        @{Name = 'trusted certificate'; Host = 'api.test'; Ca = '/certs/certificate.pem'; Expected = 200},
        @{Name = 'untrusted certificate'; Host = 'api.test'; Ca = '/etc/ssl/certs/ca-certificates.crt'; Expected = 502},
        @{Name = 'wrong hostname'; Host = 'wrong.test'; Ca = '/certs/certificate.pem'; Expected = 502}
    )) {
        $container = docker run --detach --network $networkName --publish '127.0.0.1::8080' `
            --mount "type=bind,source=$certificateDirectory,target=/certs,readonly" `
            --env "API_UPSTREAM=$($case.Host):8443" --env "API_UPSTREAM_CA_FILE=$($case.Ca)" $Image
        if ($LASTEXITCODE -ne 0 -or -not $container) { throw "Could not start the $($case.Name) proxy." }
        try {
            $binding = docker port $container '8080/tcp'
            if ($LASTEXITCODE -ne 0 -or $binding -notmatch ':(\d+)$') { throw 'Could not find the TLS proxy port.' }
            $uri = "http://127.0.0.1:$($Matches[1])/v1/probe"
            $response = $null
            for ($attempt = 0; $attempt -lt 20; $attempt++) {
                try {
                    $response = Invoke-WebRequest -Uri $uri -NoProxy -TimeoutSec 2 -SkipHttpErrorCheck
                    if ($case.Expected -ne 200 -or $response.StatusCode -eq 200) { break }
                } catch {
                    Start-Sleep -Milliseconds 500
                }
                Start-Sleep -Milliseconds 500
            }
            if (!$response -or $response.StatusCode -ne $case.Expected -or
                ($case.Expected -eq 200 -and $response.Content -ne 'verified-tls')) {
                docker logs $container
                docker logs $server
                throw "Unexpected result for $($case.Name): status $($response.StatusCode), body $($response.Content)."
            }
            Write-Output "$($case.Name) TLS behavior verified."
        } finally {
            docker rm --force $container | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "Could not remove the $($case.Name) proxy." }
            $container = $null
        }
    }
} finally {
    if ($container) {
        docker rm --force $container | Out-Null
    }
    if ($server) {
        docker rm --force $server | Out-Null
    }
    if ($network) {
        docker network rm $network | Out-Null
    }
    if ($certificateDirectory) {
        Remove-Item -LiteralPath (Join-Path $certificateDirectory 'certificate.pem'), (Join-Path $certificateDirectory 'key.pem') -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $certificateDirectory -Force
    }
    Remove-Item -LiteralPath $templateFile, $envFile -Force
}
