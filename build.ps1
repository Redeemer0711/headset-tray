# 重新编译“耳机连接小工具”
# 用法：在本文件夹里 右键 build.ps1 -> 使用 PowerShell 运行，或在终端执行：
#   pwsh -ExecutionPolicy Bypass -File .\build.ps1
#
# 这个脚本做三件事：
#   1) 用 Windows 自带的 “Segoe Fluent Icons” 矢量字体渲染托盘图标（白耳机 / 白耳机+橙点 / 白耳机+斜杠，和系统 Wi-Fi / 音量图标同款白色线条风格）和程序图标（青绿渐变圆角徽章）
#   2) 把各尺寸位图打包成标准多尺寸 .ico（16/20/24/32/40/48/64...，256 用于高清显示）
#   3) 用 .NET Framework 自带的 csc 编译 HeadsetTray.cs，把图标作为资源内嵌进 exe

$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw "找不到 .NET Framework 的编译器 csc.exe：$csc" }

Add-Type -AssemblyName System.Drawing
$glyphFont = New-Object System.Drawing.FontFamily('Segoe Fluent Icons')

# ---------- 通用工具 ----------
function Resize-Bitmap([System.Drawing.Bitmap]$src, [int]$w, [int]$h) {
  $dst = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($dst)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
  $ia = New-Object System.Drawing.Imaging.ImageAttributes
  $ia.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
  $g.DrawImage($src, (New-Object System.Drawing.Rectangle 0, 0, $w, $h), 0, 0, $src.Width, $src.Height, [System.Drawing.GraphicsUnit]::Pixel, $ia)
  $g.Dispose(); $ia.Dispose()
  return $dst
}

# 托盘图标（与系统 Wi-Fi / 音量图标同款的白色线条风格，透明底，不再是喇叭，避免和系统音量图标撞脸）：
#   state 0 未连接            ：白色耳机 + 斜杠（斜杠周围留一道透明缝，和系统“已关闭”图标一个画法）
#   state 1 已连接并使用中    ：白色耳机
#   state 2 已连接但非默认输出：白色耳机 + 右上角小橙点
function New-TrayIconBitmap([int]$state, [int]$px) {
  $ss = 4
  $big = [int]($px * $ss)
  $bmp = New-Object System.Drawing.Bitmap $big, $big, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)

  $color = [System.Drawing.Color]::White   # 和系统 Wi-Fi / 音量图标一样纯白

  # 耳机字形（Segoe Fluent Icons 的 Headphone 字形本来就是线条风）
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddString([string][char]0xE7F6, $glyphFont, 0, [single]($big * 0.98), (New-Object System.Drawing.PointF 0, 0), [System.Drawing.StringFormat]::GenericTypographic)
  $b = $path.GetBounds()
  $m = New-Object System.Drawing.Drawing2D.Matrix
  $m.Translate([single](($big - $b.Width) / 2 - $b.X), [single](($big - $b.Height) / 2 - $b.Y))
  $path.Transform($m)
  $brush = New-Object System.Drawing.SolidBrush $color
  $g.FillPath($brush, $path)
  $pen = New-Object System.Drawing.Pen $color, ([single]($big * 0.02))   # 轻微描边，让线条粗细接近系统图标
  $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
  $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
  $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
  $g.DrawPath($pen, $path)

  if ($state -eq 0) {
    # 斜杠：左上到右下；先用 SourceCopy 擦出一道透明缝，再画斜杠，像 Windows “已关闭” 图标
    $x1 = [single]($big * 0.15); $y1 = [single]($big * 0.15); $x2 = [single]($big * 0.85); $y2 = [single]($big * 0.85)
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $gap = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(0, 0, 0, 0)), ([single]($big * 0.15))
    $gap.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $gap.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($gap, $x1, $y1, $x2, $y2)
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceOver
    $sp = New-Object System.Drawing.Pen $color, ([single]($big * 0.075))
    $sp.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $sp.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($sp, $x1, $y1, $x2, $y2)
  }
  if ($state -eq 2) {
    # 小橙点：已连接但不是默认输出
    $dot = [single]($big * 0.14)
    $db = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 185, 0))
    $g.FillEllipse($db, [single]($big * 0.76 - $dot), [single]($big * 0.20 - $dot), ($dot * 2), ($dot * 2))
  }
  $g.Dispose()
  $small = Resize-Bitmap $bmp $px $px
  $bmp.Dispose()
  return $small
}

# 程序图标：青绿渐变圆角方块 + 白色耳机
function New-BadgeBitmap([int]$px) {
  $ss = 4
  $big = [int]($px * $ss)
  $bmp = New-Object System.Drawing.Bitmap $big, $big, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)

  $pad = [single]($big * 0.06)
  $w = [single]($big - 2 * $pad)
  $r = [single]($w * 0.26)
  $d = [single]($r * 2)
  $rect = New-Object System.Drawing.RectangleF $pad, $pad, $w, $w
  $shape = New-Object System.Drawing.Drawing2D.GraphicsPath
  $shape.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
  $shape.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
  $shape.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
  $shape.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
  $shape.CloseFigure()

  $c1 = [System.Drawing.Color]::FromArgb(45, 212, 160)   # #2DD4A0 左上亮
  $c2 = [System.Drawing.Color]::FromArgb(5, 150, 105)    # #059669 右下深
  $grad = [System.Drawing.Drawing2D.LinearGradientBrush]::new($rect, $c1, $c2, [single]55)
  $g.FillPath($grad, $shape)
  $gloss = [System.Drawing.Drawing2D.LinearGradientBrush]::new($rect, [System.Drawing.Color]::FromArgb(58, 255, 255, 255), [System.Drawing.Color]::FromArgb(0, 255, 255, 255), [single]90)
  $g.FillPath($gloss, $shape)

  # 白色耳机字形
  $gp = New-Object System.Drawing.Drawing2D.GraphicsPath
  $gp.AddString([string][char]0xE7F6, $glyphFont, 0, [single]($big * 0.50), (New-Object System.Drawing.PointF 0, 0), [System.Drawing.StringFormat]::GenericTypographic)
  $b = $gp.GetBounds()
  $m = New-Object System.Drawing.Drawing2D.Matrix
  $m.Translate([single](($big - $b.Width) / 2 - $b.X), [single](($big - $b.Height) / 2 - $b.Y))
  $gp.Transform($m)
  $g.FillPath([System.Drawing.Brushes]::White, $gp)
  if ($px -le 32) {
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([single]($big * 0.012))
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPath($pen, $gp)
  }
  $g.Dispose()
  $small = Resize-Bitmap $bmp $px $px
  $bmp.Dispose()
  return $small
}

# 把一张 32bpp 位图转成 ICO 里用的 DIB（BITMAPINFOHEADER + 自下而上的 BGRA 像素 + AND 掩码）
function Get-IconDibBytes([System.Drawing.Bitmap]$bmp) {
  $w = $bmp.Width; $h = $bmp.Height
  $rect = New-Object System.Drawing.Rectangle 0, 0, $w, $h
  $locked = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $stride = $locked.Stride
  $raw = New-Object byte[] ($stride * $h)
  [System.Runtime.InteropServices.Marshal]::Copy($locked.Scan0, $raw, 0, $raw.Length)
  $bmp.UnlockBits($locked)

  $ms = New-Object System.IO.MemoryStream
  $bw = New-Object System.IO.BinaryWriter $ms
  $bw.Write([uint32]40)            # biSize
  $bw.Write([int32]$w)             # biWidth
  $bw.Write([int32]($h * 2))       # biHeight（XOR + AND 两倍）
  $bw.Write([uint16]1)             # biPlanes
  $bw.Write([uint16]32)            # biBitCount
  $bw.Write([uint32]0)             # biCompression = BI_RGB
  $bw.Write([uint32]($w * $h * 4)) # biSizeImage
  $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
  for ($y = $h - 1; $y -ge 0; $y--) { $bw.Write($raw, $y * $stride, $w * 4) }

  $maskStride = [int]([Math]::Floor(($w + 31) / 32) * 4)
  $mask = New-Object byte[] ($maskStride * $h)
  for ($y = 0; $y -lt $h; $y++) {
    $srcRow = $y * $stride
    $dstRow = ($h - 1 - $y) * $maskStride
    for ($x = 0; $x -lt $w; $x++) {
      if ($raw[$srcRow + $x * 4 + 3] -eq 0) {
        $bi = $dstRow + [int][Math]::Floor($x / 8)
        $mask[$bi] = $mask[$bi] -bor (0x80 -shr ($x % 8))
      }
    }
  }
  $bw.Write($mask)
  $bw.Flush()
  return ,$ms.ToArray()   # 用逗号包一层，避免 PowerShell 把 byte[] 拆成一个个字节
}

function New-IcoBytes([System.Drawing.Bitmap[]]$bmps) {
  $dibs = @(); foreach ($b in $bmps) { $dibs += ,([byte[]](Get-IconDibBytes $b)) }
  $ms = New-Object System.IO.MemoryStream
  $bw = New-Object System.IO.BinaryWriter $ms
  $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$bmps.Count)
  $offset = 6 + 16 * $bmps.Count
  for ($i = 0; $i -lt $bmps.Count; $i++) {
    $w = $bmps[$i].Width; $h = $bmps[$i].Height
    $bw.Write([byte]($w % 256))   # 256 记作 0
    $bw.Write([byte]($h % 256))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$dibs[$i].Length)
    $bw.Write([uint32]$offset)
    $offset += $dibs[$i].Length
  }
  foreach ($d in $dibs) { $bw.Write($d) }
  $bw.Flush()
  return $ms.ToArray()
}

# ---------- 1. 生成托盘图标（3 个状态） ----------
$traySizes = 16, 20, 24, 32, 40, 48, 64
$states = @(
  @{ File = 'icon_green.ico'; State = 1 },  # 已连接并使用中：白色耳机
  @{ File = 'icon_amber.ico'; State = 2 },  # 已连接但不是默认输出：白色耳机 + 小橙点
  @{ File = 'icon_gray.ico';  State = 0 }   # 未连接：白色耳机 + 斜杠
)
foreach ($st in $states) {
  $bmps = @()
  foreach ($sz in $traySizes) { $bmps += ,(New-TrayIconBitmap $st.State $sz) }
  [System.IO.File]::WriteAllBytes((Join-Path $dir $st.File), (New-IcoBytes $bmps))
  $bmps | ForEach-Object { $_.Dispose() }
}

# ---------- 2. 生成程序图标 app.ico ----------
$appSizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$appBmps = @()
foreach ($sz in $appSizes) { $appBmps += ,(New-BadgeBitmap $sz) }
[System.IO.File]::WriteAllBytes((Join-Path $dir 'app.ico'), (New-IcoBytes $appBmps))
$appBmps | ForEach-Object { $_.Dispose() }

# ---------- 3. 编译 ----------
$exe = Join-Path $dir 'HeadsetTray.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
  "/out:$exe" "/win32icon:$dir\app.ico" "/win32manifest:$dir\app.manifest" `
  "/resource:$dir\icon_green.ico,icon_green.ico" `
  "/resource:$dir\icon_amber.ico,icon_amber.ico" `
  "/resource:$dir\icon_gray.ico,icon_gray.ico" `
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  (Join-Path $dir 'HeadsetTray.cs')
if ($LASTEXITCODE -ne 0) { throw "编译失败（退出码 $LASTEXITCODE）" }

"编译成功：$exe"
Get-Item -LiteralPath $exe | Select-Object Name, Length, LastWriteTime | Format-List
