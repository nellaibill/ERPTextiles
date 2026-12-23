# Converts a WebM recording to MP4 (H.264) with Windows' own Media Foundation encoder; nothing to install.
param([Parameter(Mandatory)] [string]$In, [Parameter(Mandatory)] [string]$Out, [int]$Width = 1920, [int]$Height = 1080, [int]$Fps = 25, [int]$BitrateKbps = 4000)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
function Wait-Op($op, [Type]$result) {
  $m = ($asTask | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0].MakeGenericMethod($result)
  $t = $m.Invoke($null, @($op)); $t.Wait(-1) | Out-Null; $t.Result
}
function Wait-OpProgress($op, [Type]$progress) {
  $m = ($asTask | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncActionWithProgress`1' })[0].MakeGenericMethod($progress)
  $t = $m.Invoke($null, @($op)); $t.Wait(-1) | Out-Null
}
[Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime] | Out-Null
[Windows.Media.Transcoding.MediaTranscoder, Windows.Media.Transcoding, ContentType = WindowsRuntime] | Out-Null
[Windows.Media.MediaProperties.MediaEncodingProfile, Windows.Media.MediaProperties, ContentType = WindowsRuntime] | Out-Null

$src = Wait-Op ([Windows.Storage.StorageFile]::GetFileFromPathAsync((Resolve-Path $In).Path)) ([Windows.Storage.StorageFile])
$dir = Split-Path -Parent ([IO.Path]::GetFullPath($Out))
$folder = Wait-Op ([Windows.Storage.StorageFolder]::GetFolderFromPathAsync($dir)) ([Windows.Storage.StorageFolder])
$dst = Wait-Op ($folder.CreateFileAsync((Split-Path -Leaf $Out), [Windows.Storage.CreationCollisionOption]::ReplaceExisting)) ([Windows.Storage.StorageFile])

$profile = [Windows.Media.MediaProperties.MediaEncodingProfile]::CreateMp4([Windows.Media.MediaProperties.VideoEncodingQuality]::HD1080p)
$profile.Audio = $null                                   # captions only: no sound track
$profile.Video.Width = $Width; $profile.Video.Height = $Height
$profile.Video.Bitrate = $BitrateKbps * 1000
$profile.Video.FrameRate.Numerator = $Fps; $profile.Video.FrameRate.Denominator = 1

$tx = New-Object Windows.Media.Transcoding.MediaTranscoder
$tx.HardwareAccelerationEnabled = $true
$prep = Wait-Op ($tx.PrepareFileTranscodeAsync($src, $dst, $profile)) ([Windows.Media.Transcoding.PrepareTranscodeResult])
if (-not $prep.CanTranscode) { throw "Windows cannot convert this file: $($prep.FailureReason)" }
Wait-OpProgress ($prep.TranscodeAsync()) ([double])
"MP4 written: $Out ($([math]::Round((Get-Item $Out).Length / 1MB, 1)) MB)"
