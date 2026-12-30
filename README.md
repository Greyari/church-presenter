<div align="center">

<img src="docs/images/hero-poster.jpg" alt="ChurchStage — Church & Stage Presentation Software" width="100%" />

# ChurchStage — Church & Stage Presentation Software

**A modern, broadcast-grade Windows desktop presentation suite built from scratch with .NET 8, WPF, MVVM, LibVLC, and SQLite.**

[![.NET 8](https://img.shields.io/badge/.NET-8.0_Windows-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![WPF](https://img.shields.io/badge/UI-WPF_MVVM-0078D4?style=for-the-badge&logo=windows&logoColor=white)](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/)
[![LibVLCSharp](https://img.shields.io/badge/Video-LibVLCSharp-FF8800?style=for-the-badge&logo=vlcmediaplayer&logoColor=white)](https://code.videolan.org/videolan/LibVLCSharp)
[![SQLite](https://img.shields.io/badge/Database-SQLite_WAL-003B57?style=for-the-badge&logo=sqlite&logoColor=white)](https://www.sqlite.org/)

*Designed as a lightweight, high-FPS alternative to ProPresenter / EasyWorship — featuring dual-buffer seamless video crossfades, a 60 FPS live kinetic typography engine, auto luma-key transparent video overlays, multi-monitor stage displays, and a streaming XML Bible engine.*

</div>

---

## Visual Showcase

### Operator Control Studio (4-Panel Dark Mode UI)
<p align="center">
  <img src="docs/images/operator-ui-showcase.jpg" alt="ChurchStage Operator Studio Interface" width="100%" />
</p>

### 3-Layer Real-Time Stage Rendering Pipeline
<p align="center">
  <img src="docs/images/architecture-pipeline.jpg" alt="ChurchStage 3-Layer Rendering Architecture" width="100%" />
</p>

### Bundled 16:9 Worship Backgrounds (Ready Out-of-the-Box)
| Sunset Ocean | Heavenly Light | Sunrise Cross | Worship Bokeh | Starry Lake |
| :---: | :---: | :---: | :---: | :---: |
| <img src="Assets/Media/01_Pantai_Senja.jpg" width="180" /> | <img src="Assets/Media/02_Tuhan_Yesus_Terang.jpg" width="180" /> | <img src="Assets/Media/03_Salib_Fajar.jpg" width="180" /> | <img src="Assets/Media/04_Cahaya_Worship_Bokeh.jpg" width="180" /> | <img src="Assets/Media/05_Langit_Bintang_Danau.jpg" width="180" /> |

---

## Key Engineering Highlights

### 1. Zero-Airspace 3-Layer Stage Engine & Seamless Crossfade
- **Dual-Buffer Preloaded Crossfade (`BgPlayerA` / `BgPlayerB`)**: Switching between any combination of `Image ↔ Image`, `Image ↔ Video`, or `Video ↔ Video` preloads the next media on the inactive LibVLC slot and waits for the **first decoded frame** before running a smooth 60 FPS `CubicEase` opacity crossfade (`400–2000 ms`), completely eliminating black frames and hard cuts.
- **No `HwndHost` Airspace Glitches**: Video frames are decoded with hardware acceleration (`--avcodec-hw=any`) directly into thread-safe `WriteableBitmap` surfaces, paired with a Win32 non-activating click-through overlay window (`WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT`) synchronized across PerMonitorV2 DPI and display changes.
- **Live Motion on Static Images**: Built-in 60 FPS Ken Burns pan/zoom motion and atmospheric floating light particles keep still worship backgrounds visually alive.

### 2. Live Kinetic Typography Engine (`KineticLyricPresenter` & `OutlinedTextBlock`)
- **Zero Pre-Rendering Needed**: Operators can type, edit, and style concert-grade kinetic lyrics live in real time without After Effects.
- **Hero Word Emphasis**: Wrap key words in `*asterisks*` (e.g., `*SEGALA SESUATU*` / `*KEBAIKAN*`) to render massive bold uppercase display typography with warm outer glow alongside lighter tracked-out/italic connector words.
- **Multiple Motion Presets**: Switch live between `EditorialKinetic`, `BeatPunch`, `CleanWorship`, and `StaticClassic` (plus entrance animations: `SlideUp`, `Crossfade`, `ZoomIn`, `BlurReveal`, `SlideDown`, `SlideLeft`) with adjustable `FontScale`, `AnimationSpeed`, and `TextAlignment`.
- **Sharp Vector Outlines & Auto-Fit**: Custom `OutlinedTextBlock` renders crisp `FormattedText` + `Geometry` strokes with binary-search auto-fit font sizing so text never clips on 1920×1080 displays.

### 3. Auto Luma-Key Transparent Lyric Video & Standalone Video Player
- **1-Click `Lirik Video` Tab**: Supports `.mov` / `.webm` alpha-channel overlays **and** standard black-background `.mp4` lyric videos (e.g., from CapCut/Canva) using an automatic real-time **Smooth Luma-Key (`RGBA → Pbgra32`)** pipeline with anti-aliased glow preservation.
- **Standalone Media / Video Player**: Dedicated LibVLC player for announcements, bumpers, and sermon clips (`.mp4`, `.mov`, `.mkv`, `.avi`) with full transport controls (Play/Pause, Stop, Scrubbing Timeline with elapsed/remaining time, Volume/Mute, Loop, and 1-click **Return to Background**).

### 4. High-Performance Bible, Song & Setlist Management
- **Pure ADO.NET SQLite (`WAL` Mode)**: Local database at `%AppData%\ChurchStage\data.db` with indexed async queries and zero ORM overhead.
- **Bilingual 66-Book Bible Engine**: Instant reference parsing in both Indonesian and English (`Yoh 3:16`, `Kej 1:1-5`, `Mzm 23`, `John 3:16`) with word-boundary auto-splitting and reference badges.
- **Streaming XML Bible Importer**: Imports **Zefania XML** and **OSIS XML** Bibles via memory-efficient `XmlReader` streaming inside SQLite transactions with live `IProgress` reporting.
- **Drag-and-Drop Setlist & JSON Persistence**: Build worship orders mixing Songs, Bible passages, and Media, reorder via drag-and-drop, and save/load `.json` setlists.

### 5. Multi-Monitor Management & Stage Confidence Display
- **Smart Monitor Routing**: Automatically routes **Operator Control** to Primary, **Audience Output** (borderless fullscreen) to Secondary, and **Stage Display** (pure black, live digital clock, large current lyrics, yellow next-slide preview) to Tertiary — with graceful 16:9 windowed fallback on single-monitor laptops and live hot-plug handling via `SystemEvents.DisplaySettingsChanged`.

---

## System Architecture

```mermaid
flowchart LR
    subgraph Operator["Operator Window (Primary Monitor)"]
        UI["4-Panel Dark UI\n(Library | Setlist | Slides + Live Editor | Preview)"]
        HK["HotkeyService\n(Focus-Safe Keyboard Map)"]
    end

    subgraph Core["MVVM & Services Layer (.NET 8)"]
        MVM["MainViewModel"]
        OVM["OutputViewModel\n(Shared State)"]
        SVM["StageViewModel"]
        VPS["VideoPlayerService\n(4-Slot LibVLC Engine:\nBgA, BgB, Overlay, Standalone)"]
        DB["DatabaseContext\n(SQLite WAL + XML Importer)"]
    end

    subgraph Outputs["Live Stage Outputs"]
        OUT["OutputWindow\n(Dual-Layer Crossfade + Standalone)"]
        OVL["OutputOverlayWindow\n(Luma-Key Video + Kinetic Lyrics + Marquee)"]
        STG["StageWindow\n(Clock + Current + Next Slide)"]
    end

    UI <--> MVM
    HK --> MVM
    MVM --> DB
    MVM --> VPS
    MVM --> OVM
    MVM --> SVM
    VPS -->|WriteableBitmap 30 FPS| OVM
    OVM --> OUT
    OVM --> OVL
    OVM -->|Mirrored 3-Layer Preview| UI
    SVM --> STG
```

---

## Tech Stack

| Layer | Technology |
| :--- | :--- |
| **Framework & Language** | .NET 8 (`net8.0-windows`), C# 12 (Nullable & ImplicitUsings enabled) |
| **Desktop UI & Pattern** | WPF (Custom Dark Theme, PerMonitorV2 DPI), MVVM (`CommunityToolkit.Mvvm`) |
| **Media & Video Engine** | `LibVLCSharp.WPF` + `VideoLAN.LibVLC.Windows` (4-slot hardware-decoded pipeline) |
| **Database & Serialization** | `Microsoft.Data.Sqlite` (Pure ADO.NET, WAL Mode), `System.Text.Json`, `XmlReader` |
| **Multi-Monitor Interop** | `System.Windows.Forms.Screen`, `SystemEvents.DisplaySettingsChanged`, Win32 `user32.dll` |

---

## Project Structure

```text
church-presenter/
├── ChurchStage.csproj            # .NET 8 WPF project configuration
├── app.manifest                  # PerMonitorV2 high-DPI awareness manifest
├── App.xaml(.cs)                 # Composition root, window orchestration, global error logging
├── Assets/Media/                 # 5 bundled 16:9 worship backgrounds + 3 transparent .mov overlays
├── Controls/
│   ├── KineticLyricPresenter.cs  # 60 FPS live kinetic typography & hero-word renderer
│   └── OutlinedTextBlock.cs      # Crisp vector-stroke text with auto-fit & letter-spacing
├── Data/
│   ├── DatabaseContext.cs        # Pure ADO.NET SQLite WAL context & async CRUD
│   ├── BibleXmlImporter.cs       # Streaming Zefania & OSIS XML importer
│   └── SeedData.cs               # Built-in public-domain hymns, KJV sample, kinetic test songs
├── Models/                       # Song, SongSlide, BibleVerse, SetlistItem, MediaItem, AppSettings
├── Services/                     # VideoPlayerService, DisplayManagerService, BibleSearchService,
│                                 # SongParserService, SetlistService, HotkeyService, AppLogger
├── Themes/
│   └── DarkTheme.xaml            # Custom pro-broadcast dark UI ResourceDictionary
├── ViewModels/                   # MainViewModel, OutputViewModel, StageViewModel,
│                                 # SongEditorViewModel, SettingsViewModel
└── Views/                        # MainWindow, OutputWindow, OutputOverlayWindow,
                                  # StageWindow, SongEditorWindow, SettingsWindow
```

---

## Getting Started

### Prerequisites
- Windows 10 / 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Build & Run
```powershell
git clone https://github.com/Greyari/church-presenter.git
cd church-presenter
dotnet restore
dotnet build
dotnet run
```

### Quick Demo Walkthrough
1. **Test Kinetic Typography**: In the **Lagu** tab, click **`Roma 8:28 (Simfoni Worship - Kinetic Test)`** and click through the slides to see `EditorialKinetic`, `BeatPunch`, and `CleanWorship` in action — or edit words live in the **Editor Lirik & Motion Live** dock.
2. **Test Dual-Buffer Crossfade**: In the **Media** tab, click between the 5 bundled backgrounds to observe smooth 1000 ms cubic-ease crossfading without flickering.
3. **Test Transparent Lyric Video**: Open the **`Lirik Video`** tab and click any bundled `.mov` sample to overlay transparent kinetic video lyrics directly over your active background.
4. **Test Bible Engine**: In the **Alkitab** tab, type `Yoh 3:16`, `Kej 1:1-5`, or `Mzm 23` and press `Enter`.

---

## Operator Keyboard Shortcuts

*(Automatically disabled while typing inside search boxes or text editors)*

| Shortcut | Action |
| :--- | :--- |
| `Right` / `Down` / `Space` / `PageDown` | Next slide (auto-advances to next Setlist item at end of song) |
| `Left` / `Up` / `PageUp` | Previous slide |
| `F1` | Clear Text |
| `F2` | Toggle Black Screen |
| `F3` | Toggle Logo Screen |
| `Esc` | Priority: (1) Close Emergency Alert → (2) Exit Black/Logo Mode → (3) Exit Output Fullscreen |

---

## License

Built for educational, portfolio, and local church presentation use. All bundled hymns, sample KJV verses, Indonesian worship test lyrics, and generated media assets are original or public-domain.
