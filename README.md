# KreatonText

A Windows text editor in C# / .NET 10 and WPF. Notepad++ habits, with an interface inspired by JetBrains Rider.

## Run

Start `KreatonText.exe`. It needs no installation and no .NET runtime (Windows 10 or later, 64-bit).
Put an empty file named `portable` next to the exe to keep settings there instead of in `%APPDATA%\KreatonText`.

    KreatonText.exe [files or folder] [--line N] [--new-instance] [--data DIR] [--software-rendering]

Use `--software-rendering` if the window stays black (old graphics drivers, some remote desktops).

## Build

Install the .NET 10 SDK and run `build.cmd`. The result is `dist\KreatonText.exe`. Tests: `dotnet run --project tests\KreatonText.Tests`. They open real windows and send real keys, so leave the keyboard alone for a minute. The solution opens in Visual Studio 2026 and Rider.

## Features

- Highlighting for about 45 languages: Batch, PowerShell, SQL, Rust, Markdown, C#, JSON, XML, YAML, TOML, Python and more
- JSON structure view: filter, jump to text, breadcrumbs, copy path, format, minify, error position. Also JSONC and JSON Lines
- CSV table: edit, sort, filter, add and remove rows and columns, paste from Excel. Only the cells you change are rewritten
- Block (column) selection and editing, and a column editor for text and number sequences
- Tabs, folder panel, structure panel, folding, bookmarks, find and replace with regex, find in files, search everywhere
- Encodings and line endings are detected and kept. Unsaved text survives closing the app
- Dark and light theme

## Keys

| Keys | Action |
|---|---|
| Shift Shift, Ctrl+P | Search files and commands |
| Alt+drag, Alt+Shift+arrows | Block selection |
| Alt+Shift+C | Column mode on or off (block selection without Alt) |
| Alt+C | Insert text or numbers in column |
| Ctrl+E | Switch text / split / structure or table |
| Ctrl+D, Ctrl+L, Ctrl+J | Duplicate, delete, join lines |
| Ctrl+Shift+Up / Down | Move lines |
| Ctrl+Q | Toggle comment |
| Ctrl+F2, F2 | Set bookmark, next bookmark |
| Ctrl+Shift+F | Find in files |
| Ctrl+Alt+M | Format JSON |
| Alt+1, Alt+7 | Files panel, Structure panel |

All shortcuts: Help > Keyboard shortcuts.

## Code

- `src/KreatonText/Core`: parsing, text operations, languages, settings. No user interface code
- `src/KreatonText/Views`: windows and controls. `DocView` is one open document, `CsvGrid` the table, `FlatTree` the tree, `Highlighter` the syntax colours
- `src/KreatonText/Themes`: `Dark.xaml` and `Light.xaml` hold the interface colours, `Controls.xaml` the control templates
- `src/KreatonText/Assets`: syntax colour themes, TOML grammar, fonts

## Third-party parts

AvalonEdit and TextMateSharp (MIT). JetBrains Mono font (SIL Open Font License).
Not affiliated with JetBrains or Notepad++.
