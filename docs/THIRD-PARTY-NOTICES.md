# Third-party notices for COG 3.0.0

COG is an independent companion to the [OpenAI Codex CLI](https://github.com/openai/codex). OpenAI, Codex, ChatGPT, Windows and other product names identify their respective products and owners. There is no sponsorship or endorsement implied by compatibility testing.

## Windows distributions

| Component | Role | Included license or notice |
|---|---|---|
| Microsoft.NETCore.App 10.0.16 for win-x64 | Self-contained application runtime | `Microsoft.NETCore.App.LICENSE.txt` and `Microsoft.NETCore.App.THIRD-PARTY-NOTICES.txt` from the runtime pack |
| Microsoft.WindowsDesktop.App 10.0.16 for win-x64 | Windows Presentation Foundation runtime | `Microsoft.WindowsDesktop.App.LICENSE.txt` from the runtime pack |
| [BouncyCastle.Cryptography 2.7.0](https://www.nuget.org/packages/BouncyCastle.Cryptography/2.7.0) | OpenPGP verification of Rust release manifests | `BouncyCastle.Cryptography.LICENSE.txt` from the locked NuGet package |

The .NET runtime licenses identify the .NET Foundation and contributors. The Bouncy Castle package license identifies The Legion of the Bouncy Castle Inc. The complete supplied license texts and accompanying runtime notices are copied into the installer payload and portable directory. The single-file build embeds their contents. In COG, open **Settings → Runtime licenses and notices** to read them.

The setup executable was built with [Inno Setup 7.1.1](https://jrsoftware.org/isinfo.php), by Jordan Russell and Martijn Laan. Its installer engine is governed by the [Inno Setup License](https://jrsoftware.org/files/is/license.txt). The compiler is a build prerequisite. COG does not distribute the compiler.

## Separately acquired software

The distribution does not include Codex, [Codex ACP](https://github.com/agentclientprotocol/codex-acp), Node.js, npm, Git, an IDE, SDKs, compilers for user projects, model weights, an Android system image or a browser. Requested packages are retrieved from their own distribution channels, or selected from your computer. Each remains subject to its publisher's terms, license and support conditions. Read applicable terms before approving a plan. The [Android SDK terms](https://developer.android.com/studio/terms) and the [Visual Studio license directory](https://visualstudio.microsoft.com/license-terms/) are especially relevant for optional installations.

Publisher URLs, package identifiers and integrity information in COG source and documentation identify compatible distributions. An integrity check on a download does not grant redistribution rights. This release offers no offline bundle of third-party development environments.

The source archive contains the COG application, tests, installation scripts and documentation from the tagged Git tree. Third-party notices apply to their respective components. They do not assign a new license to the COG project.
