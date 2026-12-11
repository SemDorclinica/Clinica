# Abre cada um dos cinco .exe como `clinica` (ConnectionStrings__Clinica: a env var vence a config
# salva e NÃO grava em %APPDATA%; a tela de Setup nunca aparece) contra o banco do montar.py.
#
# Reprova o app que:
#   * fecha sozinho, ou não aplica as migrations do código em até $Espera segundos
#     (a migration nova com TRIGGER/FK numa tabela do posto para aqui, com 42501);
#   * deixa "42501" no log de erros (leitura/escrita recusada pelo papel).
# Aprovado ou não, fotografa a janela (a moldura Blazor com a entrada) em 1024 e 1366 de largura.
# Os processos são encerrados pelo PID que este script abriu.
param(
    [Parameter(Mandatory)] [string] $Saida,
    [int] $Espera = 150
)
$ErrorActionPreference = 'Stop'
$raiz = (Resolve-Path "$PSScriptRoot/../..").Path
$psql = Join-Path $env:PGBIN 'psql.exe'
New-Item -ItemType Directory -Force -Path "$Saida/fotos", "$Saida/logs" | Out-Null

Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Tela {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettings(string d, int m, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettings(ref DEVMODE dm, int f);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    public static string Resolucao(int w, int h) {
        var dm = new DEVMODE(); dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
        if (!EnumDisplaySettings(null, -1, ref dm)) return "sem EnumDisplaySettings";
        dm.dmPelsWidth = w; dm.dmPelsHeight = h; dm.dmFields = 0x80000 | 0x100000;
        return "ChangeDisplaySettings=" + ChangeDisplaySettings(ref dm, 0);
    }
}
'@

function Sql([string] $q) { (& $psql -h 127.0.0.1 -p 5432 -U postgres -d clinica -XAt -v ON_ERROR_STOP=1 -c $q) -join "`n" }

function Foto([IntPtr] $h, [int] $largura, [string] $arquivo) {
    # A janela vai para o canto com a largura pedida e 768 de altura; depois de a moldura
    # se reajustar, a foto sai da tela quando a janela cabe nela (fiel ao que o usuário vê) e
    # pelo PrintWindow quando não cabe.
    $msg = [Tela]::Resolucao([Math]::Max($largura, 1024), 768)
    [Tela]::ShowWindow($h, 9) | Out-Null
    [Tela]::SetForegroundWindow($h) | Out-Null
    [Tela]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, $largura, 768, 0x0044) | Out-Null
    Start-Sleep -Seconds 4
    $r = New-Object Tela+RECT; [Tela]::GetWindowRect($h, [ref]$r) | Out-Null
    $w = $r.Right - $r.Left; $hh = $r.Bottom - $r.Top
    $tela = "$([Tela]::GetSystemMetrics(0))x$([Tela]::GetSystemMetrics(1))"
    $bmp = New-Object System.Drawing.Bitmap $w, $hh
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    if ($r.Right -le [Tela]::GetSystemMetrics(0) -and $r.Bottom -le [Tela]::GetSystemMetrics(1)) {
        $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size); $modo = 'tela'
    } else {
        $dc = $g.GetHdc(); [Tela]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc); $modo = 'PrintWindow'
    }
    $g.Dispose(); $bmp.Save($arquivo, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    return "${w}x${hh} (tela $tela, $modo, $msg)"
}

$ultima = (Get-ChildItem "$raiz/src/Clinica.Infrastructure/Migrations" -Filter '*.cs' |
    Where-Object { $_.BaseName -match '^\d{14}_\w+$' } | Sort-Object BaseName | Select-Object -Last 1).BaseName
$cs = "Host=127.0.0.1;Port=5432;Database=clinica;Username=clinica;Password=$($env:CLINICA_SENHA)"
$apps = 'Clinica.Recepcao', 'Clinica.Clinico', 'Clinica.Financeiro', 'Clinica.Gerente', 'Clinica.Desktop'
$resultado = @()
foreach ($app in $apps) {
    $exe = Get-ChildItem "$raiz/src/$app/bin/Release" -Recurse -Filter "$app.exe" | Select-Object -First 1
    if (-not $exe) { $resultado += [pscustomobject]@{ app = $app; aprovado = $false; motivo = 'exe não encontrado' }; continue }
    $logs = Join-Path $exe.DirectoryName 'logs'
    Remove-Item -Recurse -Force $logs -ErrorAction SilentlyContinue
    $env:ConnectionStrings__Clinica = $cs
    $p = Start-Process -FilePath $exe.FullName -WorkingDirectory $exe.DirectoryName -PassThru
    $env:ConnectionStrings__Clinica = $null
    $inicio = Get-Date; $migrou = $false; $janela = [IntPtr]::Zero
    while (((Get-Date) - $inicio).TotalSeconds -lt $Espera -and -not $p.HasExited) {
        Start-Sleep -Seconds 3
        if (-not $migrou) { $migrou = (Sql "SELECT count(*) FROM `"__EFMigrationsHistory`" WHERE `"MigrationId`"='$ultima'") -eq '1' }
        $p.Refresh(); $janela = $p.MainWindowHandle
        if ($migrou -and $janela -ne [IntPtr]::Zero -and [Tela]::IsWindowVisible($janela)) { break }
        # 42501 já no log: o veredito não muda esperando o resto dos $Espera segundos
        if (-not $migrou -and (Test-Path $logs)) {
            $parcial = try { (Get-ChildItem $logs -Recurse -File | Get-Content -Raw -ErrorAction SilentlyContinue) -join "`n" } catch { '' }
            if ($parcial -match '42501') { Start-Sleep -Seconds 3; break }
        }
    }
    if ($migrou -and -not $p.HasExited) { Start-Sleep -Seconds 8 } # a moldura termina a primeira renderização
    $segundos = [int]((Get-Date) - $inicio).TotalSeconds
    $fotos = @()
    if (-not $p.HasExited) {
        $p.Refresh(); $janela = $p.MainWindowHandle
        if ($janela -ne [IntPtr]::Zero) {
            foreach ($l in 1024, 1366) {
                try { $fotos += "${l}: " + (Foto $janela $l "$Saida/fotos/$app-$l.png") } catch { $fotos += "${l}: falhou ($_)" }
            }
        }
    }
    $saiu = $p.HasExited
    if (-not $saiu) { Stop-Process -Id $p.Id -Force }
    $textoLog = ''
    if (Test-Path $logs) {
        Copy-Item -Recurse $logs "$Saida/logs/$app"
        $textoLog = (Get-ChildItem $logs -Recurse -File | Get-Content -Raw -ErrorAction SilentlyContinue) -join "`n"
    }
    $tem42501 = $textoLog -match '42501'
    $motivo = @()
    if ($saiu) { $motivo += 'o app fechou sozinho' }
    if (-not $migrou) { $motivo += "migration $ultima não aplicada (${segundos}s)" }
    if ($tem42501) { $motivo += '42501 no log' }
    $resultado += [pscustomobject]@{
        app = $app; aprovado = ($motivo.Count -eq 0); motivo = ($motivo -join '; '); segundos = $segundos
        fotos = $fotos; trecho_42501 = (($textoLog -split "`n") | Select-String '42501' | Select-Object -First 3 | ForEach-Object { $_.Line.Trim() })
    }
}
[Tela]::Resolucao(1024, 768) | Out-Null
$resultado | ConvertTo-Json -Depth 4 | Set-Content -Encoding utf8 "$Saida/abertura.json"
$resultado | Format-Table app, aprovado, segundos, motivo -AutoSize | Out-String -Width 300 | Write-Host
if ($env:GITHUB_STEP_SUMMARY) {
    $md = @("### Abrir os cinco .exe como ``clinica`` (última migration do código: ``$ultima``)", '', '| app | resultado | s | motivo |', '|---|---|---|---|')
    foreach ($r in $resultado) { $md += "| $($r.app) | $(if ($r.aprovado) { '✅' } else { '❌' }) | $($r.segundos) | $($r.motivo) $($r.trecho_42501 -join ' ') |" }
    $md -join "`n" | Add-Content -Encoding utf8 $env:GITHUB_STEP_SUMMARY
}
if ($resultado | Where-Object { -not $_.aprovado }) { exit 1 }
