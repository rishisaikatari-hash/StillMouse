$ErrorActionPreference = 'Stop'
$template = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Guide.html.in'))
foreach ($name in @('CompactFirst','Trial','Detected','Ready','Paused','Compact','CompactPaused','ICO')) {
    $filename = if ($name -eq 'ICO') {'StillMouse.ico'} else {"$name.png"}
    $format = if ($name -eq 'ICO') {'x-icon'} else {'png'}
    $bytes = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot "Build\$filename"))
    $inline = "data:image/$format;base64," + [Convert]::ToBase64String($bytes)
    $template = $template.Replace("@@$name@@", $inline)
}
if ($template.Contains('@@')) { throw 'Missing illustration' }
$output = Join-Path $PSScriptRoot '..\How to use StillMouse.html'
[IO.File]::WriteAllText($output, $template, [Text.UTF8Encoding]::new($false))
