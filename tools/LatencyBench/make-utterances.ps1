# Generates the bench's French test utterances with a SYNTHETIC Windows voice (SAPI, "Microsoft Hortense Desktop"),
# as 16 kHz mono Int16 WAV files. Never use real recordings of people for the bench.
#   powershell -NoProfile -ExecutionPolicy Bypass -File make-utterances.ps1 -OutDir <folder>
param([Parameter(Mandatory = $true)][string]$OutDir)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Speech
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$utterances = [ordered]@{
    'ok'       = 'OK, ça marche.'
    'oui'      = 'Oui.'
    'tank'     = 'Tank, recule.'
    'record'   = "Tu peux arrêter l'enregistrement."
    'mana'     = "Je n'ai plus de mana, attends dix secondes."
    'seq-a'    = 'On attaque le boss maintenant.'
    'seq-b'    = 'Garde ton bouclier pour la deuxième phase.'
}

$format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo 16000, `
    ([System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen), ([System.Speech.AudioFormat.AudioChannel]::Mono)
$synth = New-Object System.Speech.Synthesis.SpeechSynthesizer
$synth.SelectVoice('Microsoft Hortense Desktop')
foreach ($name in $utterances.Keys) {
    $path = Join-Path $OutDir "$name.wav"
    $synth.SetOutputToWaveFile($path, $format)
    $synth.Speak($utterances[$name])
    $synth.SetOutputToNull()
    Write-Host ("{0,-8} {1}" -f $name, $path)
}
$synth.Dispose()
