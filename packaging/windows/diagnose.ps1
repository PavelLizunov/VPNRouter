
$ErrorActionPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$pd       = $env:ProgramData
$cfgYaml  = Join-Path $pd 'VPNRouter\config.yaml'
$curJson  = Join-Path $pd 'VPNRouter\config\current.json'
$stamp    = Get-Date -Format 'yyyyMMdd-HHmmss'
$outFile  = Join-Path $pd ("VPNRouter\logs\youtube-diag-$stamp.txt")
$report   = New-Object System.Collections.Generic.List[string]

function Protect-ReportText([string]$text) {
    if ($clashSecret) { return $text.Replace($clashSecret, '[redacted]') }
    return $text
}
function Line($s) { $s = Protect-ReportText $s; Write-Host $s; $report.Add($s) | Out-Null }
function Sec($s)  { Line ''; Line ('== ' + $s + ' ==') }
function Verdict($layer, $ok, $detail) {
    $detail = Protect-ReportText $detail
    $tag = if ($ok -eq $true) { '[ OK ]' } elseif ($ok -eq $false) { '[FAIL]' } else { '[ ?? ]' }
    $col = if ($ok -eq $true) { 'Green' } elseif ($ok -eq $false) { 'Red' } else { 'Yellow' }
    Write-Host ("{0} {1,-14} {2}" -f $tag, $layer, $detail) -ForegroundColor $col
    $report.Add(("{0} {1,-14} {2}" -f $tag, $layer, $detail)) | Out-Null
}
function Timed($block) {
    $sw = [Diagnostics.Stopwatch]::StartNew(); $r = & $block; $sw.Stop()
    [pscustomobject]@{ Result = $r; Ms = [int]$sw.ElapsedMilliseconds }
}

function Get-ClashLoopbackBase([string]$controller) {
    if ($controller -match '\A(?:127\.0\.0\.1|\[::1\]|localhost):([1-9][0-9]{0,4})\z' -and [int]$Matches[1] -le 65535) {
        $address = $controller -replace '^localhost:', '127.0.0.1:'
        return "http://$address"
    }
}

function Invoke-ClashProbe([string]$path, [int]$seconds) {
    if (!$clashBase) { return @{ Status = 0; Body = $null } }
    $response = $null
    try {
        $request = [Net.HttpWebRequest][Net.WebRequest]::Create($clashBase + $path)
        $request.Proxy = $null
        $request.AllowAutoRedirect = $false
        $request.Timeout = $request.ReadWriteTimeout = $seconds * 1000
        if ($clashSecret) { $request.Headers['Authorization'] = "Bearer $clashSecret" }
        $response = $request.GetResponse()
        $reader = [IO.StreamReader]::new($response.GetResponseStream())
        try {
            $body = $reader.ReadToEnd() | ConvertFrom-Json -ErrorAction Stop
            return @{ Status = [int]$response.StatusCode; Body = $body }
        } finally { $reader.Dispose() }
    } catch [Net.WebException] {
        $response = $_.Exception.Response
        if ($response) { return @{ Status = [int]$response.StatusCode; Body = $null } }
        return @{ Status = 0; Body = $null }
    } catch {
        return @{ Status = 0; Body = $null }
    } finally {
        if ($response) { $response.Dispose() }
    }
}

$clashBase = $clashSecret = $null
$cj = $null
$configReadFailed = $false
if (Test-Path -LiteralPath $curJson) {
    try {
        $cj = Get-Content -LiteralPath $curJson -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
        $controller = $cj.experimental.clash_api
        $clashBase = Get-ClashLoopbackBase $controller.external_controller
        if ($clashBase -and $controller.secret -is [string]) { $clashSecret = $controller.secret }
    } catch { $configReadFailed = $true }
}

Line ("VPNRouter YouTube diagnostic  ($stamp)")
$ver = (Get-Item 'C:\Program Files\VPNRouter\app\VPNRouter.App.exe' -EA SilentlyContinue).VersionInfo.ProductVersion
if ($ver) { Line ("app build: $ver") }

Sec 'Config'
$routingMode = 'unknown'; $strictDns = $false; $lockdown = $false; $blockQuic = $true
if (Test-Path $cfgYaml) {
    foreach ($l in Get-Content $cfgYaml) {
        if ($l -match '^\s*routing_mode\s*:\s*(\S+)')          { $routingMode = $matches[1].Trim('"').Trim("'") }
        if ($l -match '^\s*strict_dns\s*:\s*(true|false)')      { $strictDns = ($matches[1] -eq 'true') }
        if ($l -match '^\s*dns_leak_lockdown\s*:\s*(true|false)') { $lockdown = ($matches[1] -eq 'true') }
        if ($l -match '^\s*block_quic_on_tcp_proxy\s*:\s*(true|false)') { $blockQuic = ($matches[1] -eq 'true') }
    }
}
Line ("routing_mode = $routingMode | strict_dns=$strictDns | dns_leak_lockdown=$lockdown | block_quic_on_tcp_proxy=$blockQuic")
if ($routingMode -ne 'full') {
    Verdict 'config' $null "routing_mode is '$routingMode', not 'full' - this test is built for full-tunnel; results may be partial."
}

$proxyTypes = @(); $dnsFinal = '?'; $quicReject = $false; $hasUdpProxy = $false
if ($configReadFailed) { Line 'Could not read current.json.' }
if ($cj) {
    if ($cj.dns.'final') { $dnsFinal = $cj.dns.'final' }
    foreach ($o in $cj.outbounds) {
        if ($o.type -and $o.type -notin @('direct','block','dns','selector','urltest')) { $proxyTypes += $o.type }
    }
    $proxyTypes = $proxyTypes | Select-Object -Unique
    if ($proxyTypes -contains 'hysteria2' -or $proxyTypes -contains 'tuic') { $hasUdpProxy = $true }
    foreach ($r in $cj.route.rules) { if ($r.protocol -eq 'quic' -and $r.action -eq 'reject') { $quicReject = $true } }
}
Line ("proxy outbound(s) = " + ($(if ($proxyTypes) { $proxyTypes -join ',' } else { 'none?' })) + " | dns.final=$dnsFinal | quic-reject-rule=$quicReject")

Sec 'VPN / TUN'
$sb = Get-Process -Name 'sing-box' -EA SilentlyContinue
Verdict 'sing-box' ([bool]$sb) ($(if ($sb) { "running (PID $($sb.Id))" } else { 'NOT running - connect the VPN first, then re-run' }))
$tun = Get-NetAdapter -EA SilentlyContinue | Where-Object { $_.InterfaceDescription -match 'WireGuard|TUN|sing-box' -or $_.Name -match 'VPNRouter|sing-box|tun' }
Verdict 'TUN adapter' ([bool]$tun) ($(if ($tun) { ($tun.Name -join ', ') } else { 'no TUN adapter found' }))
$versionProbe = Invoke-ClashProbe '/version' 4
$clashOk = $versionProbe.Status -eq 200 -and [bool]$versionProbe.Body.version
$clashAuthFailed = $versionProbe.Status -in @(401, 403)
if ($clashOk) {
    Verdict 'Clash API' $true "serving (sing-box $($versionProbe.Body.version))"
} elseif ($clashAuthFailed) {
    Verdict 'Clash API auth' $false "Controller rejected authorization (HTTP $($versionProbe.Status))."
} else {
    Verdict 'Clash API' $false 'Active config has no responding loopback controller.'
}
if (-not $sb) { Line ''; Line 'VPN is not running - stop here, connect, and re-run.'; $report -join "`r`n" | Out-File $outFile -Encoding utf8; Line "saved: $outFile"; return }

Sec 'Proxy reachability'
$delay = $null
$delayFailed = $false
if ($clashOk) {
    $u = [uri]::EscapeDataString('http://www.gstatic.com/generate_204')
    $delayProbe = Invoke-ClashProbe "/proxies/proxy/delay?timeout=5000&url=$u" 8
    if ($delayProbe.Status -in @(401, 403)) {
        $clashAuthFailed = $true
        Verdict 'Clash API auth' $false "Delay probe authorization rejected (HTTP $($delayProbe.Status))."
    } elseif ($delayProbe.Status -eq 0) {
        Verdict 'proxy delay' $null 'The Clash controller did not respond to the delay probe.'
    } else {
        $delay = $delayProbe.Body.delay
        $delayFailed = !$delay
        Verdict 'proxy delay' (!$delayFailed) ($(if ($delay) { "$delay ms (server reachable through the tunnel)" } else { 'Proxy could not reach the test URL.' }))
    }
}
if (!$clashOk -or $clashAuthFailed) { Verdict 'proxy delay' $null 'Unavailable because the Clash controller probe failed.' }

Sec 'DNS (resolves through the tunnel in full-tunnel)'
$ytIp = $null; $gvIp = $null
foreach ($h in 'www.youtube.com','youtube.com','rr1---sn-4g5e6nzz.googlevideo.com') {
    $t = Timed { Resolve-DnsName -Name $h -Type A -EA SilentlyContinue | Where-Object { $_.IPAddress } | Select-Object -First 1 -Expand IPAddress }
    $ok = [bool]$t.Result
    if ($h -match 'youtube' -and -not $ytIp) { $ytIp = $t.Result }
    if ($h -match 'googlevideo' -and -not $gvIp) { $gvIp = $t.Result }
    Verdict "dns $h" $ok ($(if ($ok) { "$($t.Result)  ($($t.Ms) ms)" } else { "no answer ($($t.Ms) ms) - DNS via tunnel failing" }))
}

Sec 'TCP 443'
foreach ($pair in @(@('youtube', $ytIp), @('googlevideo', $gvIp))) {
    $nm = $pair[0]; $ip = $pair[1]
    if (-not $ip) { Verdict "tcp $nm" $null 'skipped (no IP from DNS)'; continue }
    $t = Timed { Test-NetConnection -ComputerName $ip -Port 443 -InformationLevel Quiet -WarningAction SilentlyContinue }
    Verdict "tcp $nm" ([bool]$t.Result) ("$ip`:443  ($($t.Ms) ms)")
}

Sec 'QUIC / HTTP-3'
if ($hasUdpProxy) {
    Verdict 'quic' $true "proxy carries UDP (hysteria2/tuic) - QUIC works natively, no block needed"
} elseif ($quicReject) {
    Verdict 'quic' $true "TCP-only proxy + QUIC reject rule present - browser falls back to TCP (correct)"
} else {
    Verdict 'quic' $false ("TCP-only proxy ($($proxyTypes -join ',')) and NO QUIC reject rule - YouTube QUIC will hang ('endless loading'). " +
        $(if ($blockQuic) { "'Block QUIC' is ON in settings but the rule is missing from current.json - reconnect to regenerate." } else { "Turn ON 'Block QUIC on TCP-only proxy' in Leak protection." }))
}

Sec 'HTTP round-trip (through the tunnel)'
foreach ($url in 'http://www.gstatic.com/generate_204','https://www.youtube.com','https://www.youtube.com/generate_204') {
    $t = Timed {
        try { [int](Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 20 -MaximumRedirection 2).StatusCode }
        catch {
            $resp = $_.Exception.Response
            if ($resp -and $resp.StatusCode) { [int]$resp.StatusCode } else { $null }
        }
    }
    $code = $t.Result
    $ok = ($code -ne $null)
    $lbl = ($url -replace '^https?://','' )
    Verdict "http $lbl" $ok ($(if ($ok) { "HTTP $code  ($($t.Ms) ms)" } else { "no response / timeout ($($t.Ms) ms)" }))
}

Sec 'Throughput (sustained download through the tunnel)'
$mbs = $null
$tmp = Join-Path $env:TEMP 'vpnr-speed.bin'
try {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Invoke-WebRequest 'https://speed.cloudflare.com/__down?bytes=10000000' -UseBasicParsing -OutFile $tmp -TimeoutSec 60
    $sw.Stop()
    $bytes = (Get-Item $tmp).Length
    $sec   = [math]::Max($sw.Elapsed.TotalSeconds, 0.001)
    $mbs   = [math]::Round(($bytes / 1MB) / $sec, 2)
    $mbps  = [math]::Round(($bytes * 8 / 1000000) / $sec, 1)
    Remove-Item $tmp -Force -EA SilentlyContinue
} catch {}
if ($mbs -ne $null) {
    $fast = ($mbs -ge 1.0)
    Verdict 'download' $fast ("$mbs MB/s ($mbps Mbps) for 10 MB" + $(if ($fast) { " - enough for HD video" } else { " - TOO SLOW; YouTube video will buffer (need ~0.5-3 MB/s)" }))
} else {
    Verdict 'download' $false 'speed test failed/timed out (very slow tunnel)'
}

Sec 'Browser-grade HTTP/2 (curl --http2)'
$h2YoutubeFailed = $false
$curlExe = Join-Path $env:SystemRoot 'System32\curl.exe'
if (-not (Test-Path $curlExe)) { $curlExe = (Get-Command curl.exe -EA SilentlyContinue | Select-Object -First 1).Source }
if (-not $curlExe -or -not (Test-Path $curlExe)) {
    Verdict 'curl' $null 'curl.exe not found - skipping (Win10+ ships it)'
} else {
    foreach ($site in 'https://www.youtube.com','https://www.google.com','https://mail.google.com') {
        $lbl  = ($site -replace '^https?://','')
        $code = ("$(& $curlExe -sS --http2 -o NUL -w '%{http_code}' --max-time 25 $site 2>$null)").Trim()
        $ok2  = ($code -match '^[2-4]\d\d$')
        if ($lbl -match 'youtube' -and -not $ok2) { $h2YoutubeFailed = $true }
        Verdict "h2 $lbl" $ok2 ($(if ($ok2) { "HTTP/2 $code" } else { "FAILED (curl exit ~ browser ERR_CONNECTION_CLOSED)" }))
    }
    $h1 = ("$(& $curlExe -sS --http1.1 -o NUL -w '%{http_code}' --max-time 25 'https://www.youtube.com' 2>$null)").Trim()
    Verdict 'h1 youtube' ($h1 -match '^[2-4]\d\d$') ("HTTP/1.1 $h1  (control: h1 ok + h2 FAIL => HTTP/2 / MTU)")
}

Sec 'MTU (fragmentation -> ERR_CONNECTION_CLOSED on big packets)'
$tunMtu = $null
Get-NetIPInterface -AddressFamily IPv4 -EA SilentlyContinue |
    Where-Object { $_.ConnectionState -eq 'Connected' } | Sort-Object InterfaceMetric |
    Select-Object -First 6 | ForEach-Object {
        Line ("  {0,-24} MTU={1} metric={2}" -f $_.InterfaceAlias, $_.NlMtu, $_.InterfaceMetric)
        if ($_.InterfaceAlias -match 'VPNRouter|sing-box|tun') { $tunMtu = $_.NlMtu }
    }
if ($tunMtu) {
    $okM = ($tunMtu -ge 1332 -and $tunMtu -le 1420)
    Verdict 'tun mtu' $okM ("$tunMtu" + $(if ($tunMtu -gt 1420) { " - high; may break VPN/proxy paths (try 1420, then 1400/1380)" } elseif ($tunMtu -lt 1332) { " - low; may break Steam SDR games (Dota 2 / CS2 / TF2)" } else { " - normal" }))
}

Sec 'IPv6'
$v6 = @(Get-NetIPAddress -AddressFamily IPv6 -EA SilentlyContinue | Where-Object { $_.IPAddress -notmatch '^(fe80|fc|fd|::1)' -and $_.PrefixOrigin -ne 'WellKnown' -and $_.SuffixOrigin -ne 'Link' })
$ytAAAA = @(Resolve-DnsName 'youtube.com' -Type AAAA -EA SilentlyContinue | Where-Object { $_.IPAddress })
$v6risk = ($v6.Count -gt 0 -and $ytAAAA.Count -gt 0)
Verdict 'ipv6' (-not $v6risk) ($(if ($v6.Count -gt 0) { "host has global IPv6 ($($v6[0].IPAddress)); youtube AAAA=$($ytAAAA.Count -gt 0)" + $(if ($v6risk) { " - browser may use IPv6 OUTSIDE the v4 tunnel -> reset" }) } else { 'no global IPv6 (fine for a v4-only tunnel)' }))

Sec 'Egress IP (should be the VPN server, not your ISP)'
$eip = $null
foreach ($svc in 'https://api.ipify.org','https://ifconfig.me/ip') { if (-not $eip) { try { $eip = (Invoke-WebRequest $svc -UseBasicParsing -TimeoutSec 10).Content.Trim() } catch {} } }
Verdict 'egress ip' ([bool]$eip) ($(if ($eip) { $eip } else { 'could not determine - outbound HTTP is failing' }))

Sec 'Live connections (Clash)'
if ($clashOk -and !$clashAuthFailed) {
    $connectionsProbe = Invoke-ClashProbe '/connections' 6
    if ($connectionsProbe.Status -in @(401, 403)) {
        $clashAuthFailed = $true
        Verdict 'Clash API auth' $false "Connection list authorization rejected (HTTP $($connectionsProbe.Status))."
    } elseif ($connectionsProbe.Status -ne 200) {
        Line "Could not read /connections."
    } else {
        $conns = $connectionsProbe.Body.connections
        $yt = $conns | Where-Object { $_.metadata.host -match 'youtube|googlevideo|ytimg|ggpht' }
        if ($yt) {
            Line ("active YouTube-related connections: " + ($yt | Measure-Object).Count)
            $yt | Select-Object -First 8 | ForEach-Object {
                Line ("  {0}:{1}  -> chains=[{2}]  up={3} dn={4}" -f $_.metadata.host, $_.metadata.destinationPort, ($_.chains -join '>'), $_.upload, $_.download)
            }
        } else { Line 'no active youtube/googlevideo connections right now (open a video, then re-run while it spins)' }
    }
}

Sec 'BEST GUESS'
if ($clashAuthFailed) {
    Line 'The Clash controller rejected authorization. Reconnect to refresh the active config and run the diagnostic again.'
} elseif ($delayFailed) {
    Line 'Server is unreachable through the tunnel -> the selected server is dead/slow. Switch servers and retest.'
} elseif ($h2YoutubeFailed) {
    Line "Browser-grade HTTP/2 to YouTube FAILED here too -> this REPRODUCES the browser's ERR_CONNECTION_CLOSED (the basic HTTP/1.1 probe was too lenient)."
    if ($tunMtu -and $tunMtu -gt 1420) {
        Line "TUN MTU is $tunMtu (>1420) -> most likely fragmentation/PMTU blackhole. Try 1420 first, then 1400/1380 on narrow paths."
    } elseif ($tunMtu -and $tunMtu -lt 1332) {
        Line "TUN MTU is $tunMtu (<1332) -> may break Steam SDR-class games. Keep it only if your path really needs a very low MTU."
    } elseif (-not $hasUdpProxy) {
        Line "Proxy is TCP-only ($($proxyTypes -join ',')) with QUIC blocked -> use a UDP server (Hysteria2/TUIC) so YouTube's QUIC works natively. If that also fails, it's MTU/HTTP-2 through the tunnel."
    } else {
        Line "Check MTU above + try a different server; the failure is at the HTTP/2 layer, not DNS/TCP."
    }
} elseif (-not $hasUdpProxy -and -not $quicReject) {
    Line "QUIC is NOT blocked on a TCP-only proxy -> classic YouTube 'endless loading'. Enable 'Block QUIC on TCP-only proxy' (or reconnect to regenerate the rule)."
} elseif ($ytIp -and -not $gvIp) {
    Line 'youtube.com resolves but googlevideo (video CDN) does not -> DNS issue specifically on the CDN domain.'
} elseif ($mbs -ne $null -and $mbs -lt 1.0) {
    Line "Bandwidth is LOW ($mbs MB/s) -> the page loads but video buffers ('slow YouTube response'). This is the server's speed/peering, not a config bug."
    Line "Try a faster server - ideally a UDP-capable one (Hysteria2 / TUIC) so YouTube's QUIC works natively instead of slow TCP-over-tunnel."
} else {
    Line 'No single obvious break above. Send this report - the per-layer timings tell us where it stalls.'
}

Line ''
$report -join "`r`n" | Out-File $outFile -Encoding utf8
Line "Report saved: $outFile"
Line 'Send me the contents of that file (or this console output).'
