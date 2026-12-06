# PrintPrep for Windows

A Windows desktop app (WPF, .NET 10) for laying out photos and PDFs and printing them on the
Canon PIXMA G2010 through **Canon's own Windows driver**. It has the same print options as the
Android app, and the layout code is a line-for-line port of the Android `LayoutEngine`, so a job
lays out the same on the phone and the PC.

This is phase 1: print prep and preview. Phase 2 (storage shared between phone and PC at
original quality) is not built yet; see [Phase 2](#phase-2-shared-storage).

## Screens

1. **Media**: add photos and PDFs with the button or by dragging files or folders onto the window.
   Each PDF page becomes its own item. Per item you can turn it 90°, change its copies, move it
   earlier or later, or remove it.
2. **Print prep**: the live preview of the current sheet on the left and the print options on the
   right, in the Android editor's tabs: Quick, Layout, Fit, Paper & quality, Colour, Pages.
3. **Preview**: one full page at a time, larger and sharper, with zoom (Fit page, Fit width, 100 %)
   and the order the pages will print in. Arrow keys or Page Up/Down change page.
4. **Settings**: which printer to use, a test page, whether to remember print options, and where
   media is read from.

## Printing: Canon's own driver and settings

PrintPrep doesn't use the Windows print dialog. It works with the printer's own driver (for the
G2010, Canon's driver that is already installed):

- **Canon's settings window.** Print opens Canon's own **Printing Preferences** (Quick Setup,
  Main, Page Setup, Maintenance), already filled in from PrintPrep: Media Type, Print Quality,
  Printer Paper Size, Orientation, Borderless Printing and Grayscale Printing. Change anything
  there and click OK: the job prints with exactly those settings, and the changes come back into
  PrintPrep so the preview matches. **Canon printer settings…** on the print-prep screen opens the
  same window without printing. To print without the window, turn off *Open Canon's settings
  before each print* in Settings.
- **Canon's own option names.** PrintPrep reads the lists from the driver itself. The Paper &
  quality tab shows Canon's Media Types (e.g. "Photo Paper Plus Glossy II") to pick exactly, and
  each tab ends with the Canon settings the job will use.
- **Kept in step.** With *Keep Canon's Printing Preferences in step with PrintPrep* on (the
  default), each change in PrintPrep is written to the printer's Printing Preferences, so Canon's
  window shows the same choices wherever it is opened in Windows. Changes made there come back
  into PrintPrep when you switch back to it. Other apps printing to the G2010 start from these
  settings too.
- **Copies and two-sided** are laid out by PrintPrep, so Canon's Copies stays at 1. The G2010 can't
  print both sides itself: PrintPrep prints the fronts, asks you to flip the stack, then prints the
  backs, like the Android app.
- **Last page first** (on by default) leaves page 1 on top of the G2010's face-up stack.
- The colour adjustments (brightness, contrast) are applied to the pixels before printing, so the
  preview matches the page.

To check the printer, use **Settings → Print a test page**: colour and grey bars, a 150 mm ruler
and frames 3 and 5 mm from the edge. Settings also shows the driver's name and the media types
and qualities it offers.

## Versions and downloads

Windows and Android are versioned and released separately:

| App | Version | Release name | Tag |
| --- | --- | --- | --- |
| Windows | 0.1.*n* (Windows build number) | PrintPrep for Windows 0.1.*n* | `windows-v0.1.n` |
| Android | 0.2.*n* (APK build number) | PrintPrep for Android 0.2.*n* (build *n*) | `build-n` |

Every push to `main` that changes `windows/` runs **Build Windows app**
(`.github/workflows/build-windows.yml`): it runs the tests, builds a self-contained
`PrintPrep-Windows-0.1.n.exe` (no .NET install needed) and publishes it as its own release.
Windows releases are never marked "Latest", because the Android app's updater installs the latest
release. Pushes that only change `windows/` don't build or release Android.

1. Open the repository's **Releases** page and pick the newest **PrintPrep for Windows** release.
2. Download `PrintPrep-Windows-0.1.n.exe` and run it. Windows SmartScreen may warn because the app
   isn't signed: choose **More info → Run anyway**.

## Build it yourself on Windows

Needs Windows 10 (1809) or later and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
cd windows
dotnet test tests/PrintPrep.Core.Tests/PrintPrep.Core.Tests.csproj
dotnet run --project src/PrintPrep.App/PrintPrep.App.csproj
```

To make the single-file `PrintPrep.exe` the workflow makes:

```powershell
dotnet publish src/PrintPrep.App/PrintPrep.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Or open `PrintPrep.Windows.slnx` in Visual Studio 2022 (17.13 or later) and press F5.

On a Mac or Linux machine with the .NET 10 SDK, `dotnet test` runs the layout tests
(`PrintPrep.Core` is plain .NET). The app itself only runs on Windows.

## Code layout

```
windows/
  src/PrintPrep.Core/        plain .NET, no Windows APIs
    Model.cs                 PrintSettings and the option enums (same as Android's Model.kt)
    LayoutEngine.cs          layout maths, ported from Android's LayoutEngine.kt
    AppPrefs.cs              settings file (%APPDATA%\PrintPrep\settings.json)
    Storage/IMediaStore.cs   where originals live; LocalFileStore for phase 1
    Driver/DriverCapabilities.cs  the driver's own options, mapped to and from PrintPrep's settings
  src/PrintPrep.App/         the WPF app
    Media/MediaDecoder.cs    photos via WIC (EXIF rotation applied), PDFs via Windows.Data.Pdf
    Rendering/               SheetRenderer (one drawing for preview and print), ColorFilter
    Printing/                Canon's settings window (DriverDialog), Printing Preferences sync
                             (DriverSync), print tickets and sending (WindowsPrinter), two-sided
                             flow (PrintJob), test page
    Views/                   the four screens and the options tabs
  tests/PrintPrep.Core.Tests/  layout engine and settings tests
```

## Phase 2: shared storage

The app never opens media files directly. It asks an `IMediaStore` for an original's bytes by
key (`PrintPrep.Core/Storage/IMediaStore.cs`), and each job item remembers only that key.
Phase 1 uses `LocalFileStore`, whose key is the file's path on this PC. Shared phone ↔ PC storage
becomes another `IMediaStore` whose keys point at the shared originals, chosen in
`App.xaml.cs`; layout, preview and printing stay as they are.

## Not in phase 1

- The per-photo editor (crop, zoom and pan inside the frame, free rotation). The settings model
  already has these fields, so the layout and printing honour them once an editor sets them.
- Saving the laid-out pages as PDF or images.
- The Android app's Gutenprint colour tones: on Windows the Canon driver does the colour.
