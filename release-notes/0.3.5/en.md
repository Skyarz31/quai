### Changed
- **One file to run**: the release's `Quai.exe` is now a tiny launcher (15 KB). Double-click it: the first time it downloads Quai with a progress bar and starts it, then it starts Quai instantly. No installer, nothing written in Windows (no registry, no shortcut, no administrator rights); Quai lives in `%LOCALAPPDATA%\Quai\app`. If the .NET 8 Desktop Runtime is missing, it downloads the edition that carries its own .NET.
- The app itself is published as `Quai-app.exe` (needs the .NET 8 Desktop Runtime) and `Quai-app-autonome.exe` (no prerequisite), for anyone who prefers to run it from a folder of their choice.
- `Install-Quai.ps1` is gone.

### Note
- Versions up to 0.3.4 cannot update to this release from inside Quai (its `Quai.exe` is now the launcher). Download `Quai.exe` from the release page once; later updates work as before.
