# Windows PowerShell 7, STA. Render the same two paths as the navigation mark.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$paths=@('M24 2 L44 13 V28 L35 33 V18 L24 12 12 19 V31 L24 38 29 35 37 40 24 47 4 36 V13 Z','M19 20 L24 17 30 20 V30 L24 33 19 30 V27 L24 24 Z')
$sizes=16,20,24,32,40,48,64,96,128,256
$images=[Collections.Generic.List[byte[]]]::new()
function New-CogBrush([string]$color) {
    [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($color))
}
foreach($size in $sizes){
    $visual=[Windows.Media.DrawingVisual]::new()
    $drawing=$visual.RenderOpen()
    $drawing.DrawRoundedRectangle((New-CogBrush '#0C1929'),$null,[Windows.Rect]::new(0,0,$size,$size),$size*.23,$size*.23)
    $drawing.PushTransform([Windows.Media.TranslateTransform]::new($size/14, $size/14))
    $drawing.PushTransform([Windows.Media.ScaleTransform]::new($size/56,$size/56))
    $drawing.DrawGeometry((New-CogBrush '#52E6D0'),$null,[Windows.Media.Geometry]::Parse($paths[0]))
    $drawing.DrawGeometry((New-CogBrush '#86B8FF'),$null,[Windows.Media.Geometry]::Parse($paths[1]))
    $drawing.Pop()
    $drawing.Pop()
    $drawing.Close()
    $render=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $render.Render($visual)
    $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($render))
    $memory=[IO.MemoryStream]::new()
    try{$png.Save($memory);$images.Add($memory.ToArray())}finally{$memory.Dispose()}
}
$icon=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot '..\src\COG\cog.ico')))
try{
    $icon.Write([uint16]0);$icon.Write([uint16]1);$icon.Write([uint16]$sizes.Length)
    $offset=6+16*$sizes.Length
    for($i=0;$i -lt $sizes.Length;$i++){
        $px=[byte]($sizes[$i]%256)
        $icon.Write($px);$icon.Write($px);$icon.Write([uint16]0)
        $icon.Write([uint16]1);$icon.Write([uint16]32)
        $icon.Write([int]$images[$i].Length);$icon.Write([int]$offset)
        $offset+=$images[$i].Length
    }
    foreach($bytes in $images){$icon.Write($bytes)}
}finally{$icon.Dispose()}
