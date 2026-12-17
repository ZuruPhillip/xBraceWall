# Run after publishing CNC and Splice in Release. Uses only local assets and a temporary WebView2 profile.
param([ValidateSet('CncStation','SpliceStation')][string]$Station = 'CncStation')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root "Application/$Station/bin/Release/net8.0-windows/publish"
$profile = Join-Path ([IO.Path]::GetTempPath()) ("xbrace-bim-" + [guid]::NewGuid())
$env:WEBVIEW2_USER_DATA_FOLDER = $profile
$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS = '--disable-background-networking --host-resolver-rules="MAP * ~NOTFOUND" --use-angle=swiftshader --enable-unsafe-swiftshader'
$env:PATH = (Join-Path $publish 'runtimes/win-x64/native') + ';' + $env:PATH
Add-Type -AssemblyName PresentationFramework
foreach ($name in 'BimWallData','Microsoft.Web.WebView2.Core','Microsoft.Web.WebView2.Wpf') {
    Add-Type -Path (Join-Path $publish "$name.dll")
}
function Wait-BimResult([System.Threading.Tasks.Task]$Task) {
    $limit = [DateTime]::UtcNow.AddSeconds(60)
    while (-not $Task.IsCompleted) {
        if ([DateTime]::UtcNow -gt $limit) { throw "WebView2 timed out at $($MyInvocation.ScriptLineNumber): $($MyInvocation.Line.Trim())" }
        $frame = [Windows.Threading.DispatcherFrame]::new()
        $null = [Windows.Threading.Dispatcher]::CurrentDispatcher.BeginInvoke(
            [Windows.Threading.DispatcherPriority]::Background, [action]{ $frame.Continue = $false })
        [Windows.Threading.Dispatcher]::PushFrame($frame)
        Start-Sleep -Milliseconds 5
    }
    $Task.GetAwaiter().GetResult()
}
$view = [Microsoft.Web.WebView2.Wpf.WebView2]::new()
$window = [Windows.Window]::new()
$window.Width = 1024
$window.Height = 720
$window.ShowInTaskbar = $false
$window.ShowActivated = $false
$window.Opacity = 0
$window.Content = $view
$result = @{ error=$null }
$run = [action]{
try {
    Write-Host "$Station initializing WebView2"
    $startup.task.GetAwaiter().GetResult()
    Write-Host "$Station runtime ready"
    $core = $view.CoreWebView2
    $core.AddWebResourceRequestedFilter('*',[Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext]::All)
    $checks = @{ external=0; edge=$false; loaded=$false }
    $core.add_WebResourceRequested({ param($s,$e)
        if ($e.Request.Uri -match '^https?:') {
            $checks.external++
            $e.Response = $core.Environment.CreateWebResourceResponse($null,403,'Offline','')
        }
    })
    $core.add_WebMessageReceived({ param($s,$e)
        if ($e.TryGetWebMessageAsString() -match '^edgeMeasure:\{') { $checks.edge = $true }
    })
    $core.add_NavigationCompleted({ param($s,$e) $checks.loaded=$e.IsSuccess })
    $core.Navigate(([Uri](Join-Path $publish 'Resources/Bim/BimWall3D.html')).AbsoluteUri)
    $limit = [DateTime]::UtcNow.AddSeconds(60)
    while (!$checks.loaded -and [DateTime]::UtcNow -lt $limit) { $null = Wait-BimResult ([Threading.Tasks.Task]::Delay(50)) }
    if (!$checks.loaded) { throw 'Offline HTML did not load' }
    $raw = Get-Content (Join-Path $root 'Application/CncStation/Resources/TestMjsons/Wall1.mjson') -Raw
    foreach ($i in 0,1,2) {
        $scene = [BimWallData.BimScene]::Build($raw.Replace('v0.0.0',"v0.0.$i"))
        $argument = ConvertTo-Json $scene -Compress
        $script = @"
(() => {
 if (!loadWallData($argument) || !document.querySelector('canvas')) return false;
 for (const k of ['wall','slices','joints','dim','rebars']) { toggleLayer(k,false); toggleLayer(k,true); }
 setLanguage('en'); if(document.documentElement.lang !== 'en-US') return false;
 setLanguage('zh'); resetCamera();
 return document.documentElement.lang === 'zh-CN' && document.querySelector('#info-panel').style.display === 'block';
})()
"@
        if ((Wait-BimResult ($core.ExecuteScriptAsync($script))) -ne 'true') { throw "V00$i render failed" }
        Write-Host "$Station V00$i scene ready"
        $checks.edge = $false
        $null = Wait-BimResult ($core.ExecuteScriptAsync("for(let x=8;x<innerWidth;x+=32) for(let y=8;y<innerHeight;y+=32) window.dispatchEvent(new MouseEvent('mousemove',{clientX:x,clientY:y}));"))
        $null = Wait-BimResult ([Threading.Tasks.Task]::Delay(500))
        if (!$checks.edge) { throw "V00$i edge measurement missing" }
        Write-Host "$Station V00$i offline model, layers, languages and edge measurement OK"
    }
    if ($checks.external) { throw 'Unexpected network request' }
} catch {
    $result.error = $_
} finally {
    $view.Dispose()
    $window.Close()
    $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if ([IO.Path]::GetDirectoryName($profile).TrimEnd('\') -eq $temp.TrimEnd('\') -and
        [IO.Path]::GetFileName($profile) -match '^xbrace-bim-[a-f0-9-]{36}$' -and (Test-Path -LiteralPath $profile)) {
        Start-Sleep -Milliseconds 600
        Remove-Item -LiteralPath $profile -Recurse -Force
    }
}
}
# Let the WPF dispatcher return to its native message loop during runtime startup.
$startup = @{ task=$null; deadline=[DateTime]::UtcNow.AddSeconds(45) }
$timer = [Windows.Threading.DispatcherTimer]::new()
$timer.Interval = [TimeSpan]::FromMilliseconds(50)
$timer.add_Tick({
    try {
        if ($null -eq $startup.task) {
            $startup.task = $view.EnsureCoreWebView2Async($null)
        } elseif ($startup.task.IsCompleted) {
            $timer.Stop()
            $run.Invoke()
        } elseif ([DateTime]::UtcNow -gt $startup.deadline) {
            throw 'WebView2 initialization timed out'
        }
    } catch {
        $result.error = $_
        $timer.Stop()
        $view.Dispose()
        $window.Close()
    }
})
$timer.Start()
$null = $window.ShowDialog()
if ($result.error) { throw $result.error }
