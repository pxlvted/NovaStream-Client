# Generates the transparent, looping snowfall GIF used by the Lunar Christmas preset.
$width = 256
$height = 144
$frames = 12
$random = [Random]::new(1225)
$flakes = 1..64 | ForEach-Object {
    [pscustomobject]@{ X = $random.Next(0, $width); Y = $random.Next(0, $height); Speed = $random.Next(1, 4) }
}
$bytes = [Collections.Generic.List[byte]]::new()
function Add-Word([int]$value) {
    $bytes.Add([byte]($value -band 255))
    $bytes.Add([byte](($value -shr 8) -band 255))
}
function Add-Ascii([string]$value) {
    foreach ($character in [Text.Encoding]::ASCII.GetBytes($value)) { $bytes.Add($character) }
}
function Add-Block([byte[]]$data) {
    for ($offset = 0; $offset -lt $data.Length; $offset += 255) {
        $length = [Math]::Min(255, $data.Length - $offset)
        $bytes.Add([byte]$length)
        for ($index = 0; $index -lt $length; $index++) { $bytes.Add($data[$offset + $index]) }
    }
    $bytes.Add(0)
}
Add-Ascii 'GIF89a'
Add-Word $width
Add-Word $height
$bytes.AddRange([byte[]]@(0xF0, 0, 0, 0, 0, 0, 237, 248, 255))
$bytes.AddRange([byte[]]@(0x21, 0xFF, 0x0B))
Add-Ascii 'NETSCAPE2.0'
$bytes.AddRange([byte[]]@(3, 1, 0, 0, 0))
for ($frame = 0; $frame -lt $frames; $frame++) {
    $pixels = [byte[]]::new($width * $height)
    foreach ($flake in $flakes) {
        $x = ($flake.X + $frame * $flake.Speed) % $width
        $y = ($flake.Y + $frame * $flake.Speed * 2) % $height
        $pixels[$y * $width + $x] = 1
    }
    # Transparency index 0; dispose each frame before showing the next.
    $bytes.AddRange([byte[]]@(0x21, 0xF9, 4, 9, 9, 0, 0, 0))
    $bytes.Add(0x2C)
    Add-Word 0
    Add-Word 0
    Add-Word $width
    Add-Word $height
    $bytes.Add(0)
    $bytes.Add(2) # LZW minimum code size
    # Clear before each pixel, so every code stays three bits wide.
    $packed = [Collections.Generic.List[byte]]::new()
    $bits = 0
    $bitCount = 0
    foreach ($pixel in $pixels) {
        foreach ($code in @(4, [int]$pixel)) {
            $bits = $bits -bor ($code -shl $bitCount)
            $bitCount += 3
            if ($bitCount -ge 8) {
                $packed.Add([byte]($bits -band 255))
                $bits = $bits -shr 8
                $bitCount -= 8
            }
        }
    }
    $bits = $bits -bor (5 -shl $bitCount)
    $bitCount += 3
    while ($bitCount -gt 0) {
        $packed.Add([byte]($bits -band 255))
        $bits = $bits -shr 8
        $bitCount -= 8
    }
    Add-Block $packed.ToArray()
}
$bytes.Add(0x3B)
$destination = Join-Path $PSScriptRoot '..\src\NovaStream.Desktop\Assets\winter-snow.gif'
[IO.File]::WriteAllBytes($destination, $bytes.ToArray())
