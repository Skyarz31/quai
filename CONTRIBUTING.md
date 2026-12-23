# Contributing to Wander

Pull requests are welcome, small ones too: a typo, a better translation, a bug fix. You do not need to ask first for those.

For a new feature or a big change, [open an issue](https://github.com/Skyarz31/wander/issues) before you write the code, so that nobody works for nothing.

Wander is made by one person, so an answer can take some time.

## Send a pull request

1. **Fork** the repository (the **Fork** button at the top of its page), then clone your copy.
2. **Create a branch** for your change: `git switch -c fix-the-thing`.
3. **Build it.** The tools you need and the commands are in [Build](README.md#build).
4. **Try it** without touching your own Wander: `Wander.exe --secondary` opens a separate test window that does not change your settings. Leave the **Windows** page of its settings alone: those switches are real.
5. **Run the tests**: `dotnet test tests/Wander.Tests/Wander.Tests.csproj`. If you fix a bug, add a test that failed before your fix.
6. **Push, then open the pull request.** Say what changes for the user and how you checked it. For something visible, add a picture before and after.

## Correct or add a translation

- **Correct one:** edit `src/Wander/Locales/<language>.json`, right on the GitHub website if you like. The English text on the left is the key: change only the text on the right.
- **Add a language:** see [Translations](README.md#translations).
- **New text in the app:** it needs a line in every language file, or a test fails. For a language you do not speak, put the English text there and say so in the pull request.

## What Wander never does

A pull request that breaks one of these cannot be merged:

- No telemetry, no account, no ads.
- `explorer.exe` is never changed.
- Anything that changes Windows is asked first and can be undone, including by **Uninstall** and `Wander.exe --cleanup`.
- Administrator rights are never taken without the prompt of Windows.
- No file of the user is lost: when in doubt, Wander keeps both.

[How it works](docs/HOW-IT-WORKS.md) and [Architecture](docs/ARCHITECTURE.md) explain where things are.

By sending a pull request, you agree that your work is published under the [MIT license](LICENSE) of the project.
