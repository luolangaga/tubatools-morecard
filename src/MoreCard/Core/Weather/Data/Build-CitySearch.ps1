param(
    [Parameter(Mandatory)] [string] $SourceZip,
    [string] $Destination = (Join-Path $PSScriptRoot 'city-search.tsv.gz')
)
$ErrorActionPreference = 'Stop'
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $SourceZip).Path)
try {
    $reader = [IO.StreamReader]::new($zip.GetEntry('cities15000.txt').Open())
    $file = [IO.File]::Create($Destination)
    $gzip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionLevel]::Optimal)
    $writer = [IO.StreamWriter]::new($gzip, [Text.UTF8Encoding]::new($false))
    try {
        while ($null -ne ($line = $reader.ReadLine())) {
            $p = $line.Split([char]9)
            if ($p.Length -lt 15 -or $p[6] -ne 'P') { continue }
            $all = $p[3].Split(',') | Where-Object { $_.Length -ge 2 -and $_.Length -le 60 -and -not $_.Contains('|') }
            $han = @($all | Where-Object { $_ -match '^[\u3400-\u9fff]{2,}$' })
            # A short label backed by its municipal alias is preferred over nicknames.
            $local = $null
            foreach ($label in $han) {
                if ($han -ccontains ($label + [char]0x5e02)) { $local = $label; break }
            }
            if (-not $local -and $han.Count -gt 0) { $local = $han[0] }
            $roman = @($all | Where-Object { $p[8] -in @("CN","TW","HK","MO") -and $_ -cmatch "^[a-z]+(?: [a-z]+){1,4}$" }); $aliases = @($p[2]) + $han + $roman | Select-Object -Unique
            $writer.WriteLine(@($p[4], $p[5], $p[1], $local, $p[8], $p[14], ($aliases -join '|')) -join [char]9)
        }
    } finally {
        $writer.Dispose()
        $reader.Dispose()
    }
} finally { $zip.Dispose() }
