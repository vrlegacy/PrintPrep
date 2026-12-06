# PrintPrep for Windows

A Windows desktop app (WPF, .NET 10) for laying out photos and PDFs and printing them on the
Canon PIXMA G2010 through **Canon's own Windows driver**. It has the same print options as the
Android app, and the layout code is a line-for-line port of the Android `LayoutEngine`, so a job
lays out the same on the phone and the PC.

Photos and PDFs can come from this PC or from the **shared library**: one library for the phone and
the PC, kept at original quality in your Google Drive (see [Shared library](#shared-library) and
[SHARED-LIBRARY.md](../SHARED-LIBRARY.md)).

## Screens

1. **Media**: add photos and PDFs with the button or by dragging files or folders onto the window,
   or pick them from the shared library. Each PDF page becomes its own item. Per item you can turn it 90°, change its copies, move it
   earlier or later, or remove it.
2. **Print prep**: the live preview of the current sheet on the left and the print options on the
   right, in the Android editor's tabs: Quick, Layout, Fit, Paper & quality, Colour, Pages.
3. **Preview**: one full page at a time, larger and sharper, with zoom (Fit page, Fit width, 100 %)
   and the order the pages will print in. Arrow keys or Page Up/Down change page.
4. **Shared library**: sign in with Google, then add library files to the job, upload from this PC
   (button or drag and drop) or remove files. The same library as in the Android app.
5. **Settings**: which printer to use, a test page, whether to remember print options, and the
   shared library's sign-in and "save added files to the library" option.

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

**Updates from inside the app** (from 0.1.6 on): when PrintPrep starts, and with **Settings →
Check for updates**, it looks for the newest *PrintPrep for Windows* release (Android releases are
ignored). If there is a newer one it asks, downloads the exe next to the running one, swaps them and
restarts; print options are kept. The previous exe is left as `*.old` and deleted on the next start.
If PrintPrep runs from a folder it can't write to, the new exe is saved to Downloads instead. A
version you say "No" to isn't offered again at start-up (Check for updates still offers it).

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
    Storage/IMediaStore.cs   where originals live; LocalFileStore reads files where they are
    Storage/DriveLibrary.cs  the shared library in Google Drive, DriveMediaStore, RoutingStore
    Driver/DriverCapabilities.cs  the driver's own options, mapped to and from PrintPrep's settings
    Updates/ReleaseFeed.cs   finds the newest Windows build on the Releases page
  src/PrintPrep.App/         the WPF app
    Media/MediaDecoder.cs    photos via WIC (EXIF rotation applied), PDFs via Windows.Data.Pdf
    Rendering/               SheetRenderer (one drawing for preview and print), ColorFilter
    Printing/                Canon's settings window (DriverDialog), Printing Preferences sync
                             (DriverSync), print tickets and sending (WindowsPrinter), two-sided
                             flow (PrintJob), test page
    Library/                 Google sign-in (GoogleAuth) and the shared library's state (SharedLibrary)
    Updating/                in-app updates: download, swap the exe, restart (Updater, UpdatePrompt)
    Views/                   the screens and the options tabs
  tests/PrintPrep.Core.Tests/  layout engine, settings, driver options, Drive client and update tests
```

## Shared library

The app never opens media files directly. It asks an `IMediaStore` for an original's bytes by
key (`PrintPrep.Core/Storage/IMediaStore.cs`), and each job item remembers only that key. Files
on this PC have their path as the key (`LocalFileStore`). Files from the shared library have
`gdrive:<file id>` (`DriveMediaStore`, which downloads each original once into
`%LOCALAPPDATA%\PrintPrep\library`). `RoutingStore` sends each key to the right one, so layout,
preview and printing don't know the difference.

Sign-in opens Google's page in the browser. Google then sends the browser back to PrintPrep on
127.0.0.1, and the sign-in is kept encrypted for your Windows user in
`%APPDATA%\PrintPrep\google.dat`. The Google client ID comes from repository secrets at build time.
Builds without them work, but the library screen says sign-in isn't set up. The one-time Google
Cloud setup is in [SHARED-LIBRARY.md](../SHARED-LIBRARY.md).

## Not built yet

- The per-photo editor (crop, zoom and pan inside the frame, free rotation). The settings model
  already has these fields, so the layout and printing honour them once an editor sets them.
- Saving the laid-out pages as PDF or images.
- The Android app's Gutenprint colour tones: on Windows the Canon driver does the colour.
