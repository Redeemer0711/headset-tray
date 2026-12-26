# 重新编译“耳机连接小工具”
# 用法：在本文件夹里 右键 build.ps1 -> 使用 PowerShell 运行，或在终端执行：
#   pwsh -ExecutionPolicy Bypass -File .\build.ps1
#
# 这个脚本做三件事：
#   1) 用 Windows 自带的 “Segoe Fluent Icons” 矢量字体渲染托盘图标（绿/橙耳机、灰喇叭）和程序图标（绿色圆角徽章）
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

# 把一个字形画成 px×px 的透明底位图（先 4 倍超采样再缩小，边缘更顺滑）
# muteBadge = true 时在右下角叠加一个“灰底白叉”的静音小圆标
function New-GlyphBitmap([int]$code, [int]$px, [System.Drawing.Color]$color, [single]$thicken, [bool]$muteBadge = $false) {
  $ss = 4
  $big = [int]($px * $ss)
  $bmp = New-Object System.Drawing.Bitmap $big, $big, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddString([string][char]$code, $glyphFont, 0, [single]($big * 0.98), (New-Object System.Drawing.PointF 0, 0), [System.Drawing.StringFormat]::GenericTypographic)
  $b = $path.GetBounds()
  $m = New-Object System.Drawing.Drawing2D.Matrix
  $m.Translate([single](($big - $b.Width) / 2 - $b.X), [single](($big - $b.Height) / 2 - $b.Y))
  $path.Transform($m)
  $brush = New-Object System.Drawing.SolidBrush $color
  $g.FillPath($brush, $path)
  if ($thicken -gt 0) {
    $pen = New-Object System.Drawing.Pen $color, ([single]($thicken * $ss))
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPath($pen, $path)
  }
  if ($muteBadge) {
    $r = [single]($big * 0.235)
    $cx = [single]($big * 0.76)
    $cy = [single]($big * 0.76)
    $d = $r * 2
    # 白底外圈 + 深灰内圆 + 白色叉号（两层同心圆画白边，边缘干净对齐）
    $wBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
    $g.FillEllipse($wBrush, ($cx - $r), ($cy - $r), $d, $d)
    $ri = [single]($r * 0.80)
    $gBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(79, 86, 99))
    $g.FillEllipse($gBrush, ($cx - $ri), ($cy - $ri), ($ri * 2), ($ri * 2))
    $xp = [System.Drawing.Pen]::new([System.Drawing.Color]::White, [single]($big * 0.065))
    $xp.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $xp.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $off = [single]($big * 0.085)
    $g.DrawLine($xp, ($cx - $off), ($cy - $off), ($cx + $off), ($cy + $off))
    $g.DrawLine($xp, ($cx - $off), ($cy + $off), ($cx + $off), ($cy - $off))
    $xp.Dispose(); $wBrush.Dispose(); $gBrush.Dispose()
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

# ---------- 1. 生成托盘图标（耳机连接状态 + 音量/静音同步） ----------
$traySizes = 16, 20, 24, 32, 40, 48, 64
$cGreen = [System.Drawing.Color]::FromArgb(61, 220, 151)
$cAmber = [System.Drawing.Color]::FromArgb(255, 185, 0)
$cGray  = [System.Drawing.Color]::FromArgb(160, 166, 179)
$states = @(
  @{ File = 'icon_green.ico';      Code = 0xE7F6; Color = $cGreen; Thick = 1.6; Badge = $false },  # 绿：已连接并在用
  @{ File = 'icon_green_mute.ico'; Code = 0xE7F6; Color = $cGreen; Thick = 1.6; Badge = $true  },  # 绿耳机 + 静音角标
  @{ File = 'icon_amber.ico';      Code = 0xE7F6; Color = $cAmber; Thick = 1.6; Badge = $false },  # 橙：已连接但不是默认输出
  @{ File = 'icon_amber_mute.ico'; Code = 0xE7F6; Color = $cAmber; Thick = 1.6; Badge = $true  },  # 橙耳机 + 静音角标
  @{ File = 'icon_gray.ico';       Code = 0xE995; Color = $cGray;  Thick = 1.2; Badge = $false },  # 灰：未连接，音量 67-100%
  @{ File = 'icon_gray_mid.ico';   Code = 0xE994; Color = $cGray;  Thick = 1.2; Badge = $false },  # 灰：未连接，音量 34-66%
  @{ File = 'icon_gray_low.ico';   Code = 0xE993; Color = $cGray;  Thick = 1.2; Badge = $false },  # 灰：未连接，音量 1-33%
  @{ File = 'icon_gray_mute.ico';  Code = 0xE74F; Color = $cGray;  Thick = 1.2; Badge = $false }   # 灰：未连接且已静音/音量 0
)
foreach ($st in $states) {
  $bmps = @()
  foreach ($sz in $traySizes) { $bmps += ,(New-GlyphBitmap $st.Code $sz $st.Color $st.Thick $st.Badge) }
  [System.IO.File]::WriteAllBytes((Join-Path $dir $st.File), (New-IcoBytes $bmps))
  $bmps | ForEach-Object { $_.Dispose() }
}

# ---------- 2. 生成程序图标 app.ico ----------
$appSizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$appBmps = @()
foreach ($sz in $appSizes) { $appBmps += ,(New-BadgeBitmap $sz) }
[System.IO.File]::WriteAllBytes((Join-Path $dir 'app.ico'), (New-IcoBytes $appBmps))
$appBmps | ForEach-Object { $_.Dispose() }

# ---------- 3. 编译（内嵌托盘图标和 vivo TWS 5 通知效果图） ----------
$earbudsPng = Join-Path $dir 'earbuds_vivo_tws5.png'
if (-not (Test-Path -LiteralPath $earbudsPng)) { throw "找不到通知效果图素材：$earbudsPng" }
$exe = Join-Path $dir 'HeadsetTray.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
  "/out:$exe" "/win32icon:$dir\app.ico" "/win32manifest:$dir\app.manifest" `
  "/resource:$dir\icon_green.ico,icon_green.ico" `
  "/resource:$dir\icon_green_mute.ico,icon_green_mute.ico" `
  "/resource:$dir\icon_amber.ico,icon_amber.ico" `
  "/resource:$dir\icon_amber_mute.ico,icon_amber_mute.ico" `
  "/resource:$dir\icon_gray.ico,icon_gray.ico" `
  "/resource:$dir\icon_gray_mid.ico,icon_gray_mid.ico" `
  "/resource:$dir\icon_gray_low.ico,icon_gray_low.ico" `
  "/resource:$dir\icon_gray_mute.ico,icon_gray_mute.ico" `
  "/resource:$earbudsPng,earbuds_vivo_tws5.png" `
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  (Join-Path $dir 'HeadsetTray.cs')
if ($LASTEXITCODE -ne 0) { throw "编译失败（退出码 $LASTEXITCODE）" }

"编译成功：$exe"
Get-Item -LiteralPath $exe | Select-Object Name, Length, LastWriteTime | Format-List