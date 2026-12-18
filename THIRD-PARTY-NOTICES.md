# Third-party notices

GTA 6 Mod Manager is released under the [GNU General Public License v3.0 or later](LICENSE). The
installers also contain the open-source components listed below, each under its own licence. Their
copyright notices and licence texts are reproduced here, as those licences require.

| Component | Used for | Licence | Copyright |
| --- | --- | --- | --- |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) (and its Fluent theme, colour picker, X11, Win32 and FreeDesktop parts) | The user interface | MIT | The AvaloniaUI Project |
| [Avalonia.Fonts.Inter](https://github.com/AvaloniaUI/Avalonia) | Packages the Inter typeface | MIT | The AvaloniaUI Project |
| [Inter](https://github.com/rsms/inter) | The app's typeface | SIL Open Font License 1.1 | The Inter Project Authors |
| [ANGLE](https://chromium.googlesource.com/angle/angle) (Windows only) | Graphics on Windows | BSD 3-Clause | The ANGLE Project Authors |
| [SkiaSharp](https://github.com/mono/SkiaSharp) and [Skia](https://skia.org/) | Drawing | MIT (SkiaSharp), BSD 3-Clause (Skia) and others | Microsoft Corporation, Xamarin, Google and others |
| [HarfBuzzSharp](https://github.com/mono/SkiaSharp) and [HarfBuzz](https://github.com/harfbuzz/harfbuzz) | Text shaping | MIT (HarfBuzzSharp), "Old MIT" (HarfBuzz) | Microsoft Corporation, Xamarin, the HarfBuzz authors |
| [MicroCom.Runtime](https://github.com/kekekeks/MicroCom) | Used by Avalonia | MIT | Nikita Tsukanov |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) (Linux only) | The tray icon and desktop integration | MIT | Tom Deseyn |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | App structure (view models) | MIT | .NET Foundation and Contributors |
| [SharpCompress](https://github.com/adamhathcock/sharpcompress) | Opening 7z and RAR archives | MIT | Adam Hathcock |
| [.NET runtime](https://github.com/dotnet/runtime) | Runs the app (bundled, so no .NET install is needed) | MIT | .NET Foundation and Contributors |

Some of these include third-party code of their own. Their full notices are kept word for word in
the [licenses](licenses) folder:

- [licenses/dotnet-runtime-THIRD-PARTY-NOTICES.txt](licenses/dotnet-runtime-THIRD-PARTY-NOTICES.txt): code included in the .NET runtime.
- [licenses/skiasharp-harfbuzzsharp-THIRD-PARTY-NOTICES.txt](licenses/skiasharp-harfbuzzsharp-THIRD-PARTY-NOTICES.txt): Skia, HarfBuzz and the libraries they use.
- [licenses/communitytoolkit-mvvm-ThirdPartyNotices.txt](licenses/communitytoolkit-mvvm-ThirdPartyNotices.txt): code included in CommunityToolkit.Mvvm.
- [licenses/angle-LICENSE.txt](licenses/angle-LICENSE.txt): ANGLE's BSD 3-Clause licence.

## MIT License

The components marked MIT above are each provided under the following licence, with these
copyright notices:

- Avalonia, Avalonia.Fonts.Inter: Copyright 2013-2026 © The AvaloniaUI Project
- SkiaSharp, HarfBuzzSharp: Copyright (c) 2015-2016 Xamarin, Inc.; Copyright (c) 2017-2018 Microsoft Corporation.
- MicroCom.Runtime: Copyright 2021 © Nikita Tsukanov
- Tmds.DBus.Protocol: Copyright Tom Deseyn
- CommunityToolkit.Mvvm: Copyright (c) .NET Foundation and Contributors. All rights reserved.
- SharpCompress: Copyright (c) 2025 Adam Hathcock
- .NET runtime: Copyright (c) .NET Foundation and Contributors. All rights reserved.

```
Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## Inter: SIL Open Font License 1.1

Copyright (c) 2016 The Inter Project Authors (https://github.com/rsms/inter)

```
This Font Software is licensed under the SIL Open Font License, Version 1.1.
This license is copied below, and is also available with a FAQ at:
http://scripts.sil.org/OFL

-----------------------------------------------------------
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION & CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) and the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, INCLUDING ANY GENERAL,
SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, WHETHER IN AN
ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF THE USE OR
INABILITY TO USE THE FONT SOFTWARE OR FROM OTHER DEALINGS IN THE FONT
SOFTWARE.
```
