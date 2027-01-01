# Kreaton Text

[![Release](https://img.shields.io/github/v/release/kreaton/KreatonText)](https://github.com/kreaton/KreatonText/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Windows](https://img.shields.io/badge/platform-Windows-lightgrey)
![.NET 10](https://img.shields.io/badge/.NET-10-lightgrey)
![WPF](https://img.shields.io/badge/UI-WPF-lightgrey)
[![GitHub stars](https://img.shields.io/github/stars/kreaton/KreatonText?style=flat&logo=github&color=yellow)](https://github.com/kreaton/KreatonText/stargazers)

⭐ If Kreaton Text earns a place on your machine, [star it on GitHub](https://github.com/kreaton/KreatonText). It's free, made by one developer, and stars are how other people find it. I'd also be grateful if you <a href="https://www.buymeacoffee.com/phejndorf"><img src="https://img.shields.io/badge/buy%20me%20a%20coffee-FFDD00?style=flat&logo=buymeacoffee&logoColor=black" alt="buy me a coffee ☕" align="top"></a> to show your appreciation.

⬇️ **[Download the installer](https://github.com/kreaton/KreatonText/releases/latest/download/KreatonText-win-Setup.exe)** · [How to install](#install)

![Kreaton Text with an XML file open: the structure on the left, the text on the right](images/screenshot.png)

**A text editor for code, JSON, XML and CSV files, for Windows.**

Tabs, block editing and shortcuts as in Notepad++, with an interface inspired by JetBrains Rider. JSON and XML files open with their structure beside the text, and CSV files open as a table you can edit.

## Install

**[Download the installer](https://github.com/kreaton/KreatonText/releases/latest/download/KreatonText-win-Setup.exe)** and run it. If your PC doesn't have the .NET 10 Desktop Runtime yet, the installer adds it.

The installer isn't code-signed and not many people have downloaded it yet, so expect warnings along the way.

The [illustrated install guide](https://kreaton.github.io/WindowsApps/#install) shows each step, and also covers [other blockers](https://kreaton.github.io/WindowsApps/#blocked) such as Smart App Control, antivirus and work PCs.

**You only need to install it once: the app updates itself.** It checks for a newer version each time it starts, downloads it in the background and installs it when you close the app.

## What it does

- Highlights about 45 languages: Batch, PowerShell, SQL, Rust, Markdown, C#, JSON, XML, YAML, TOML, Python and more
- **JSON**: a structure view you can filter and click to jump to the text, breadcrumbs, copy path, format, minify and the position of errors. Also reads JSON with comments and JSON Lines
- **XML**: the same structure view for elements, attributes and text, with XPath, format and the position of errors. Also for XAML, SVG, project and config files
- **CSV**: a table where you can edit, sort, filter, add and remove rows and columns, and paste from Excel. Only the cells you change are rewritten
- Block (column) selection and editing, and a column editor that fills in text or number sequences
- Tabs, a folder panel, a structure panel, folding and bookmarks
- Find and replace with regular expressions, find in files, and search everywhere
- Detects and keeps encodings and line endings
- Keeps unsaved text when you close the app
- Dark and light theme

## Keyboard shortcuts

**Help > Keyboard shortcuts** lists them all. The most used:

| Key | Action |
| --- | --- |
| Shift Shift, Ctrl+P | Search files and commands |
| Alt+drag, Alt+Shift+arrows | Block selection |
| Alt+Shift+C | Column mode on or off (block selection without Alt) |
| Alt+C | Insert text or numbers in a column |
| Ctrl+E | Switch between text, split, and structure or table |
| Ctrl+D, Ctrl+L, Ctrl+J | Duplicate, delete, join lines |
| Ctrl+Shift+Up, Ctrl+Shift+Down | Move lines |
| Ctrl+Q | Toggle comment |
| Ctrl+F2, F2 | Set a bookmark, go to the next one |
| F3, Shift+F3 | Find next, previous |
| Ctrl+Shift+F | Find in files |
| Ctrl+Alt+M | Format JSON or XML |
| Alt+1, Alt+7 | Files panel, structure panel |

## Good to know

- **Tools > "Edit with Kreaton Text" in the Explorer menu** adds the app to the right-click menu for files. Uninstalling removes it again.
- **Tools > Use Kreaton Text for "Edit" in the Explorer menu** makes Windows' own **Edit** command open Kreaton Text instead of Notepad or PowerShell ISE, and adds **Edit** to text and code files that have none. File types where another program has taken over Edit are left alone, and so is what a double-click does. Choosing it again, or uninstalling, brings the original command back.
- Settings, open tabs and unsaved text are in `%AppData%\KreatonText`.
- **Portable:** unpack [KreatonText-win-Portable.zip](https://github.com/kreaton/KreatonText/releases/latest/download/KreatonText-win-Portable.zip) instead of installing. It keeps its settings in a `data` folder of its own, and needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
- If the window stays black (old graphics drivers, some remote desktops), start the app with `--software-rendering`.
- The only network traffic is the update check against this repository's releases.
- The version is shown in **Help > About Kreaton Text**, with the build time and commit.

The app can also be started from a command line:

```
KreatonText.exe [files or folder] [--line N] [--new-instance] [--data DIR] [--software-rendering]
```

## Credits

Made by Per Hejndorf, with Claude (Anthropic). **About** lists the libraries too.

- [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) (MIT), the text editor control
- [TextMateSharp](https://github.com/danipen/TextMateSharp) by Daniel Peñalba (MIT), for the syntax highlighting, with the grammars from Visual Studio Code
- [JetBrains Mono](https://www.jetbrains.com/lp/mono/) (SIL Open Font License 1.1), the font
- [Velopack](https://velopack.io) (MIT), for installs and updates

© 2026 Per Hejndorf

---

## For developers

The app is built with WPF on .NET 10. Installs and updates use Velopack.

| Folder | What's there |
|---|---|
| `src/KreatonText/Core` | Parsing, text operations, languages, settings. No user interface code |
| `src/KreatonText/Views` | Windows and controls: `DocView` is one open document, `CsvGrid` the table, `FlatTree` the tree, `Highlighter` the syntax colours |
| `src/KreatonText/Views/MainWindow.Commands.cs` | All commands, with their shortcuts, are defined once here |
| `src/KreatonText/Themes` | `Dark.xaml` and `Light.xaml` hold the interface colours, `Controls.xaml` the control templates |
| `src/KreatonText/Assets` | Syntax colour themes, the TOML grammar, fonts and icons |
| `src/KreatonText/BuildInfo`, `Updater`, `Program` | Version stamping, background updates and Velopack's start-up hook |
| `tests/KreatonText.Tests` | xUnit tests: `CoreTests` for parsing, text operations and settings, `UiTests` for editing, saving and searching in the real window |
| `samples` | Files to try the app with; the tests open them too |

### Build and run

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). You can also open `KreatonText.slnx` in a Visual Studio version that supports .NET 10, or in Rider.

```powershell
dotnet build KreatonText.slnx
```

```powershell
dotnet run --project src/KreatonText
```

A build you run this way shares its settings with the installed app. Add `-- --data some-folder` to keep them apart.

### Test

```powershell
dotnet test tests/KreatonText.Tests
```

The UI tests open real windows outside the screen and replace what is on the clipboard. One test moves the mouse, so it only runs on the build server, or when `KREATONTEXT_MOUSE_TESTS` is set to `1`.

### Releases

Every push to `main` runs the tests and, if they pass, builds and publishes the next version as a GitHub release (`.github/workflows/release.yml`, which runs `src/KreatonText/BuildRelease.ps1` with [Velopack](https://velopack.io)). To push without releasing, add `[skip ci]` to the commit message. To build an installer locally without publishing, run `src\KreatonText\BuildRelease.ps1 -LocalOnly`. It needs the vpk tool at the same version as the Velopack package:

```powershell
dotnet tool install -g vpk --version 1.3.39-g8d2844f
```

The repository must stay public, because the update check reads its releases without logging in.

### Versioning

Major.Minor is set by hand in [`Directory.Build.props`](Directory.Build.props). `BuildRelease.ps1` continues the patch number from the latest GitHub release with that Major.Minor; local builds are x.y.0. The .NET SDK adds the git commit, and `Directory.Build.props` stamps the build time.

## Changelog

See [CHANGELOG.md](https://github.com/kreaton/KreatonText/blob/changelog/CHANGELOG.md) for what changed in each release. It is rebuilt from the commit history after every release (`.github/workflows/changelog.yml`).

## License & Authorship

This project is distributed under the terms of the [MIT License](LICENSE).

**AI authorship note:** Most of the source code in this repository was generated with AI coding agents (Claude Code), under my direction and review. Purely AI-generated material may not be eligible for copyright protection in some jurisdictions. To the extent any part of this project is protected by copyright, it is licensed under the MIT License, and the license's warranty and liability disclaimers apply to the project as a whole.

<!-- notices:start -->
### Independent development

Kreaton Text is an independent, personal project developed by Per Hejndorf. It is not affiliated with, endorsed by or sponsored by JetBrains, Notepad++, Microsoft or any other rights holder. Product names and logos are trademarks of their respective owners and are used only to identify the services and tools the project works with.

### Third-party notices and asset provenance

[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists every third-party library the project uses, with version, licence, source and whether it was modified. It also records where the icon, font and images came from and how they are licensed.
<!-- notices:end -->
