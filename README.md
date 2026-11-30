<div align="center">

# 👋 Hi, I'm Glenn Watson

[![Microsoft MVP](https://img.shields.io/badge/Microsoft%20MVP-Developer%20Technologies-blue?style=for-the-badge&logo=microsoft&logoColor=white)](https://mvp.microsoft.com/en-US/PublicProfile/5001321)
[![Sponsor](https://img.shields.io/badge/-Sponsor-EA4AAA?style=for-the-badge&logo=github-sponsors&logoColor=white)](https://github.com/sponsors/glennawatson)

**Lead maintainer of [ReactiveUI](https://github.com/reactiveui)** · .NET libraries, Roslyn analyzers and developer tooling · Melbourne, Australia 🇦🇺

[![Blog](https://img.shields.io/badge/Blog-glennwatson.net-1F6FEB?style=flat&logo=rss&logoColor=white)](https://glennwatson.net)
[![LinkedIn](https://img.shields.io/badge/-LinkedIn-0A66C2?style=flat&logo=linkedin&logoColor=white)](https://linkedin.com/in/glennawatson)
[![GitHub followers](https://img.shields.io/github/followers/glennawatson?style=flat&logo=github&label=Followers)](https://github.com/glennawatson)

</div>

---

## 🏆 About Me

- 🎖️ [**Microsoft MVP**](https://mvp.microsoft.com/en-US/PublicProfile/5001321) in Developer Technologies since 2019
- 🏛️ Former [**.NET Foundation**](https://dotnetfoundation.org/) Board Member (until Feb 2026)
- ⚡ Lead maintainer of the **[ReactiveUI](https://github.com/reactiveui)** project, including Refit, Splat and Akavache
- 📦 Author and maintainer of .NET packages with **300M+ combined downloads** on NuGet
- 🔍 Author of the **StyleSharp**, **PerformanceSharp**, **SecuritySharp** and **PublicApiSharp** Roslyn analyzers
- 🌏 Based in Melbourne, Australia

I build .NET libraries and the tooling around them. Most of my time goes into the ReactiveUI family: moving it to .NET 10 and .NET 11, making it trimming and Native AOT friendly, and replacing runtime reflection with source generators. Alongside that I write Roslyn analyzers, managed C# codecs, a PDF viewer designed for neurodivergent readers, a cross-platform code signing tool, documentation generators, and agent skills for C# work.

---

## 🛠️ Tech I Work With

<p>
  <img src="https://img.shields.io/badge/.NET-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET"/>
  <img src="https://img.shields.io/badge/C%23-239120?style=for-the-badge&logo=csharp&logoColor=white" alt="C#"/>
  <img src="https://img.shields.io/badge/Roslyn-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt="Roslyn"/>
  <img src="https://img.shields.io/badge/Native%20AOT-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt="Native AOT"/>
  <img src="https://img.shields.io/badge/Reactive%20Extensions-B7178C?style=for-the-badge&logo=reactivex&logoColor=white" alt="Rx.NET"/>
  <img src="https://img.shields.io/badge/ReactiveUI-EA4AAA?style=for-the-badge" alt="ReactiveUI"/>
  <img src="https://img.shields.io/badge/Avalonia-8B44AC?style=for-the-badge" alt="Avalonia"/>
  <img src="https://img.shields.io/badge/MAUI-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET MAUI"/>
  <img src="https://img.shields.io/badge/WPF-0C54C2?style=for-the-badge&logo=windows&logoColor=white" alt="WPF"/>
</p>

---

## 📦 Featured Projects

> Stars and download counts are live shields and update automatically.

### 🔗 ReactiveUI

| Repository | Description | Stars | Latest | Downloads |
|---|---|---|---|---|
| [**refit**](https://github.com/reactiveui/refit) | Type-safe REST library: turns a REST API into a C# interface and generates the HttpClient code | ![](https://img.shields.io/github/stars/reactiveui/refit?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/Refit?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/Refit?style=flat-square&label=) |
| [**ReactiveUI**](https://github.com/reactiveui/ReactiveUI) | Composable, cross-platform MVVM inspired by functional reactive programming | ![](https://img.shields.io/github/stars/reactiveui/ReactiveUI?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/ReactiveUI?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/ReactiveUI?style=flat-square&label=) |
| [**Primitives**](https://github.com/reactiveui/Primitives) | Allocation-conscious reactive library on `IObservable<T>`, built for trimming and Native AOT | ![](https://img.shields.io/github/stars/reactiveui/Primitives?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/ReactiveUI.Primitives?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/ReactiveUI.Primitives?style=flat-square&label=) |
| [**Splat**](https://github.com/reactiveui/splat) | Service location, logging and cross-platform building blocks | ![](https://img.shields.io/github/stars/reactiveui/splat?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/Splat?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/Splat?style=flat-square&label=) |
| [**Akavache**](https://github.com/reactiveui/Akavache) | Async, persistent key-value store on SQLite | ![](https://img.shields.io/github/stars/reactiveui/Akavache?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/Akavache?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/Akavache?style=flat-square&label=) |
| [**ReactiveUI.Validation**](https://github.com/reactiveui/ReactiveUI.Validation) | Validation helpers for ReactiveUI apps | ![](https://img.shields.io/github/stars/reactiveui/ReactiveUI.Validation?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/ReactiveUI.Validation?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/ReactiveUI.Validation?style=flat-square&label=) |

### ⚙️ Source Generators

Compile-time code generation that replaces runtime reflection, so apps stay trimmable and Native AOT friendly.

| Package | Description | Stars | Latest | Downloads |
|---|---|---|---|---|
| [**ReactiveUI.SourceGenerators**](https://github.com/reactiveui/ReactiveUI.SourceGenerators) | `[Reactive]`, `[ObservableAsProperty]`, `[ReactiveCommand]` and `[IViewFor]` generate properties, commands and views | ![](https://img.shields.io/github/stars/reactiveui/ReactiveUI.SourceGenerators?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/ReactiveUI.SourceGenerators?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/ReactiveUI.SourceGenerators?style=flat-square&label=) |
| [**ReactiveUI.Binding**](https://github.com/reactiveui/ReactiveUI.SourceGenerators/blob/main/docs/ReactiveUI.Binding.md) | `WhenChanged`, `Bind` and `ToProperty` generated at compile time, with no expression trees, for WPF, WinForms, MAUI, Avalonia and Uno | ![](https://img.shields.io/github/stars/reactiveui/ReactiveUI.SourceGenerators?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/ReactiveUI.Binding?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/ReactiveUI.Binding?style=flat-square&label=) |
| [**Splat.DI.SourceGenerator**](https://github.com/reactiveui/Splat.DI.SourceGenerator) | Splat dependency injection registrations generated at compile time, with constructor and property injection | ![](https://img.shields.io/github/stars/reactiveui/Splat.DI.SourceGenerator?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/Splat.DependencyInjection.SourceGenerator?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/Splat.DependencyInjection.SourceGenerator?style=flat-square&label=) |
| [**Primitives.ObservableEvents**](https://github.com/reactiveui/Primitives) | Exposes .NET events as `IObservable<T>` properties, generated at compile time | ![](https://img.shields.io/github/stars/reactiveui/Primitives?style=flat-square&label=) | ![](https://img.shields.io/nuget/v/ReactiveUI.Primitives.ObservableEvents?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/ReactiveUI.Primitives.ObservableEvents?style=flat-square&label=) |

Refit also generates its HttpClient implementations at compile time.

### 🔍 Code Quality

| Repository | Description | Stars | Downloads |
|---|---|---|---|
| [**RoslynCommonAnalyzers**](https://github.com/glennawatson/RoslynCommonAnalyzers) | Fast Roslyn analyzers and code fixes: StyleSharp (style), PerformanceSharp (performance) and SecuritySharp (security) | ![](https://img.shields.io/github/stars/glennawatson/RoslynCommonAnalyzers?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/StyleSharp.Analyzers?style=flat-square&label=) |
| [**PublicApiSharp**](https://github.com/glennawatson/PublicApiRoslynGenerator) | Keeps text baselines of a library's public API and fails the build when the API changes | ![](https://img.shields.io/github/stars/glennawatson/PublicApiRoslynGenerator?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/PublicApiSharp.Analyzers?style=flat-square&label=) |

### 📚 Documentation

| Repository | Description | Stars | Downloads |
|---|---|---|---|
| [**NuStreamDocs**](https://github.com/glennawatson/NuStreamDocs) | A fast, MkDocs-compatible documentation site generator written in C# | ![](https://img.shields.io/github/stars/glennawatson/NuStreamDocs?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/NuStreamDocs?style=flat-square&label=) |
| [**SourceDocParserLib**](https://github.com/glennawatson/SourceDocParserLib) | Generates Markdown API reference pages from C# assemblies | ![](https://img.shields.io/github/stars/glennawatson/SourceDocParserLib?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/SourceDocParser?style=flat-square&label=) |

### 🚀 Releases and Code Signing

| Repository | Description | Stars | Downloads |
|---|---|---|---|
| [**GitReleaseNoteGenerator**](https://github.com/glennawatson/GitReleaseNoteGenerator) | Release notes from Git history, with Nerdbank.GitVersioning support | ![](https://img.shields.io/github/stars/glennawatson/GitReleaseNoteGenerator?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/GitReleaseNoteGenerator?style=flat-square&label=) |
| [**SafeSign**](https://github.com/glennawatson/SafeSign) | Cross-platform code signing CLI and libraries with cloud KMS and HSM providers, shipped as Native AOT binaries | ![](https://img.shields.io/github/stars/glennawatson/SafeSign?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/SafeSign?style=flat-square&label=) |

### 🎬 Documents and Media

| Repository | Description | Stars | Downloads |
|---|---|---|---|
| [**HyperPDF**](https://github.com/glennawatson/HyperPDF) | A calm PDF viewer for Linux, Windows and macOS, designed for people with ADHD or autism and for low vision | ![](https://img.shields.io/github/stars/glennawatson/HyperPDF?style=flat-square&label=) | [Releases](https://github.com/glennawatson/HyperPDF/releases) |
| [**HyperCodecs**](https://github.com/glennawatson/HyperCodecs) | Managed C# audio and video decoders (AAC, MP3, FLAC, Opus, Vorbis, H.264, H.265) with no native libraries | ![](https://img.shields.io/github/stars/glennawatson/HyperCodecs?style=flat-square&label=) | ![](https://img.shields.io/nuget/dt/HyperCodecs?style=flat-square&label=) |

### 🤖 AI and Agents

| Repository | Description | Stars | Downloads |
|---|---|---|---|
| [**CSharpAgentSkills**](https://github.com/glennawatson/CSharpAgentSkills) | Agent skills for C# and .NET: performance, async, TUnit, Roslyn analysis and rewriting, and verification | ![](https://img.shields.io/github/stars/glennawatson/CSharpAgentSkills?style=flat-square&label=) | – |
| [**dotnet-mtp-coverage-mcp**](https://github.com/glennawatson/dotnet-mtp-coverage-mcp) | MCP server that lets agents analyse code coverage from Microsoft.Testing.Platform test projects | ![](https://img.shields.io/github/stars/glennawatson/dotnet-mtp-coverage-mcp?style=flat-square&label=) | – |
| [**ClaudeConverter**](https://github.com/glennawatson/ClaudeConverter) | Native AOT compatibility layer that runs coding agents on other model providers | ![](https://img.shields.io/github/stars/glennawatson/ClaudeConverter?style=flat-square&label=) | – |

---

## 📊 GitHub Stats

<div align="center">

<img alt="Most-used languages across my public repositories" src="./assets/top-languages.svg" width="495"/>

[![GitHub Streak](https://streak-stats.demolab.com?user=glennawatson&hide_border=true&theme=tokyonight)](https://git.io/streak-stats)

[![Glenn's activity graph](https://github-readme-activity-graph.vercel.app/graph?username=glennawatson&theme=tokyo-night&hide_border=true&area=true)](https://github.com/Ashutosh00710/github-readme-activity-graph)

[![Trophies](https://github-profile-trophy.vercel.app/?username=glennawatson&theme=tokyonight&no-frame=true&row=1&column=7)](https://github.com/ryo-ma/github-profile-trophy)

</div>

---

## 💖 Sponsor

If my work has helped you or your team, please consider [sponsoring me on GitHub](https://github.com/sponsors/glennawatson). Sponsorship directly funds maintenance and new releases of ReactiveUI, the analyzers and the rest of my open source work.

[![Sponsor Glenn](https://img.shields.io/badge/-Sponsor%20on%20GitHub-EA4AAA?style=for-the-badge&logo=github-sponsors&logoColor=white)](https://github.com/sponsors/glennawatson)
