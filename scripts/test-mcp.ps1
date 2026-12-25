# PowerShell 7. Read-only integration check against the local Windows power catalog.
param([string]$Configuration = 'Release')
$ErrorActionPreference='Stop'
$exe=(Resolve-Path "$PSScriptRoot\..\bin\$Configuration\PowerOptionEditor.Mcp.exe").Path
$p=[Diagnostics.Process]::new()
$p.StartInfo.FileName=$exe
$p.StartInfo.UseShellExecute=$false
$p.StartInfo.CreateNoWindow=$true
$p.StartInfo.RedirectStandardInput=$true
$p.StartInfo.RedirectStandardOutput=$true
$p.StartInfo.StandardOutputEncoding=[Text.UTF8Encoding]::new($false)
$p.StartInfo.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
$p.Start() | Out-Null
function Invoke-PowerRequest($method,$parameters){
 $msg=@{jsonrpc='2.0';id=1;method=$method;params=$parameters} | ConvertTo-Json -Compress -Depth 12
 $p.StandardInput.WriteLine($msg)
 $reply=$p.StandardOutput.ReadLine() | ConvertFrom-Json -Depth 40
 if($reply.error){throw ($reply.error|ConvertTo-Json)}
 if($reply.result.isError){throw $reply.result.content[0].text}
 if($method -eq 'tools/call'){return ($reply.result.content[0].text | ConvertFrom-Json -Depth 40)}
 return $reply.result
}
function Invoke-PowerTool($name,$arguments=@{}){Invoke-PowerRequest 'tools/call' @{name=$name;arguments=$arguments}}
try {
    $hello = Invoke-PowerRequest initialize @{protocolVersion='2025-11-25';capabilities=@{};clientInfo=@{name='test';version='1'}}
    if ($hello.protocolVersion -ne '2025-11-25') { throw 'Initialization failed' }
    $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
    $tools = (Invoke-PowerRequest 'tools/list' @{}).tools
    if ($tools.name -contains 'apply_power_changes') { throw 'Write tool visible in read-only mode' }
    $snapshot = Invoke-PowerTool get_power_snapshot
    $page = $snapshot.daily
    $rows = @($page.items)
    while ($null -ne $page.nextOffset) {
        $page = (Invoke-PowerTool get_power_snapshot @{scheme=$snapshot.scheme;offset=$page.nextOffset}).daily
        $rows += $page.items
    }
    if (!$rows.Count -or $rows.Count -ne $page.total) { throw 'Incomplete snapshot' }
    foreach ($tool in 'get_system_info','list_power_schemes','list_profiles','list_power_groups','list_power_settings','analyze_power_policy','compare_power_settings') {
        Invoke-PowerTool $tool | Out-Null
    }
    foreach ($target in $snapshot.targets) {
        $list = Invoke-PowerTool list_power_settings @{scheme=$target.id;limit=1}
        if (!$list.total) { throw "Empty target $($target.id)" }
    }
    if ($snapshot.profiles.Count) {
        $first = $snapshot.profiles[0]
        $overrides = @(Invoke-PowerTool get_profile_settings @{profile=$first.id})
        if ($first.count -ne $overrides.Count) { throw 'Scenario count mismatch' }
    }
    $item = $rows | Where-Object { $_.alias -and $null -ne $_.ac } | Select-Object -First 1
    if ($item) {
        $detail = Invoke-PowerTool get_power_setting @{setting=$item.alias}
        $search = Invoke-PowerTool search_power_settings @{query=$item.setting}
        if ($detail.values.setting -ne $item.setting -or !$search.total) { throw 'Lookup mismatch' }
        $preview = Invoke-PowerTool preview_power_changes @{changes=@(@{setting=$item.alias;ac=$item.ac})}
        if ($preview.count -or $preview.token) { throw 'Unexpected preview' }
    }
    $part = Invoke-PowerTool export_power_settings
    $body = $part.xml
    while ($null -ne $part.nextOffset) {
        $part = Invoke-PowerTool export_power_settings @{snapshot=$part.snapshot;offset=$part.nextOffset}
        $body += $part.xml
    }
    $diff = Invoke-PowerTool preview_power_import @{xml=$body}
    if ($diff.count -or $diff.skipped -or $diff.token) { throw 'Round-trip mismatch' }
    "PASS $($tools.Count) tools, $($rows.Count) settings, $($snapshot.overrides.Count) overrides, XML round trip"
}
finally {
    $p.StandardInput.Close()
    $p.WaitForExit(3000) | Out-Null
    $p.Dispose()
}