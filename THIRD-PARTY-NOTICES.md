# Third-party notices

**Kreaton Text** is © 2026 Per Hejndorf and is licensed under the [MIT License](LICENSE), except where stated below. This file lists the third-party components and assets it uses, each under its own licence. Licence texts and copyright notices are kept by the upstream projects at the *Source* links; a notice that has to travel with the app is at the end of this file, which is installed with it.

_Last reviewed: 2026-12-30. Versions are the ones resolved in this repository at that date; Dependabot keeps them current, so check the project files for the exact version of a given release._

## Libraries included in the application

| Library | Version | Licence | Source | Modified |
|---|---|---|---|---|
| AvalonEdit | 6.3.1.120 | MIT | [NuGet](https://www.nuget.org/packages/AvalonEdit/6.3.1.120) · [source](https://github.com/icsharpcode/AvalonEdit) | No |
| TextMateSharp | 3.0.2 | MIT | [NuGet](https://www.nuget.org/packages/TextMateSharp/3.0.2) · [source](https://github.com/danipen/TextMateSharp) | No |
| TextMateSharp.Grammars, with grammars from Visual Studio Code and its extensions | 3.0.2 | MIT; some grammars come from other projects under their own licences | [NuGet](https://www.nuget.org/packages/TextMateSharp.Grammars/3.0.2) · [source](https://github.com/danipen/TextMateSharp) · [grammars](https://github.com/microsoft/vscode/tree/main/extensions) | No |
| GregsEx (used by TextMateSharp) | 0.7.2 | MIT; contains tables generated from Oniguruma (BSD-2-Clause) | [NuGet](https://www.nuget.org/packages/GregsEx/0.7.2) · [source](https://github.com/sebastienros/gregsex) | No |
| Velopack | 1.3.39-g8d2844f | MIT | [NuGet](https://www.nuget.org/packages/Velopack/1.3.39-g8d2844f) · [source](https://github.com/velopack/velopack) | No |

## Assets

| Asset | Licence | Notes |
|---|---|---|
| JetBrains Mono (`src/KreatonText/Assets/Fonts`) | SIL Open Font License 1.1 | © 2020 The JetBrains Mono Project Authors, [source](https://github.com/JetBrains/JetBrainsMono). Not modified. The licence, `JetBrainsMono-OFL.txt`, is installed with the app |
| App icon (`src/KreatonText/Assets/KreatonText.ico`, `KreatonText.png`) | MIT, as this repository | Made for this project |
| Syntax colour themes and TOML grammar (`src/KreatonText/Assets/Themes`, `Grammars`) | MIT, as this repository | Made for this project |
| Buy Me a Coffee button (`src/KreatonText/Assets/bmc-button.png`) | Buy Me a Coffee brand asset | Used as a link to the author's page |
| Sample files (`samples`) | MIT, as this repository | Made-up data |
| Screenshot (`images/screenshot.png`) | MIT, as this repository | Taken of the app itself |

## Runtime requirements, not included

| Component | Licence | Source |
|---|---|---|
| .NET 10 Desktop Runtime | MIT | [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0); the installer adds it when missing |

## Development tools, not included

| Tool | Licence | Used for |
|---|---|---|
| xUnit, Microsoft.NET.Test.Sdk | Apache-2.0 / MIT | The test project |
| vpk (Velopack CLI) | MIT | Packing releases |

## Oniguruma notice

```
Copyright (c) 2002-2021  K.Kosako  <kkosako0@gmail.com>
All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
following conditions are met: 1. Redistributions of source code must retain the above copyright notice, this list of
conditions and the following disclaimer. 2. Redistributions in binary form must reproduce the above copyright notice,
this list of conditions and the following disclaimer in the documentation and/or other materials provided with the
distribution.

THIS SOFTWARE IS PROVIDED BY THE AUTHOR AND CONTRIBUTORS ``AS IS'' AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING,
BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN
NO EVENT SHALL THE AUTHOR OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA,
OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF
ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```
