# Calling modelr from a script

Into a file or another program, output is plain text: no color, no redrawing, no wrapped lines. Go by the exit code, not the
words: 0 worked, 1 failed, 2 mistyped, 130 stopped.

`make` ends when everything is made **and** saved, so the next line can use the files. With several jobs, it is 1 if any failed;
the others are still saved.

## PowerShell: one picture for each line of a file

```powershell
foreach ($line in Get-Content props.txt) {
    modelr make image $line --save-to D:\Games\Art
    if ($LASTEXITCODE -ne 0) { Write-Warning "Not made: $line" }
}
```

## PowerShell: queue a lot and collect it in the morning

```powershell
Get-Content props.txt | ForEach-Object { modelr make image $_ --no-wait --save-to D:\Games\Art }
modelr save    # the next day; each goes to the folder it was queued with
```

## Bash: picture to game-ready model

```bash
set -e
modelr make image "a wooden barrel, plain background" --name barrel --save-to art
modelr make model --picture art/barrel.png --name barrel --save-to art
modelr make game-ready --model art/barrel.glb --name barrel-game --save-to art
```

If `art/barrel.png` was already there, the new one is `barrel-2.png`. Use an empty folder when a script counts on a name.

## Things to know

- One job runs at a time on the Mac. Starting several `modelr make` at once is safe, but not faster.
- `modelr health` gives one reading and ends when it isn't in a terminal.
- `modelr` must be on the PATH: a terminal or service opened before the app first ran doesn't have it. The whole path also works:
  `%LOCALAPPDATA%\Modelr\current\cli\modelr.exe`.
