# Shared library (phone + PC)

The Android and Windows apps share one media library: photos and PDFs kept at **original quality**
in the user's own **Google Drive**, in a folder called **PrintPrep Library**. Sign in with the same
Google account in both apps and they see the same files. Only the media is shared. Each app keeps
its own print settings.

- **Windows:** the **Shared library** screen (left rail), or **From shared library…** on the Media
  screen. Sign in once. You can then add files to the job, upload from the PC (button or drag and
  drop) or remove files. Settings has the same sign-in status.
- **Android:** **Shared library (phone + PC)** on Home. Sign in once. You can then add files to the
  job, upload from the phone or remove files.
- **Saving added files to the library:** while signed in, photos and PDFs you add to a job are
  uploaded to the library too, once, so the other device has them. Turn this off in either app (the
  library screen; on Windows also in Settings).
- **Remove** moves a file to the Drive trash, where you can restore it for 30 days.
- PrintPrep asks only for the `drive.file` permission. It sees only the files it put into its own
  folder, nothing else in the Drive. Downloaded originals are cached on each device
  (`%LOCALAPPDATA%\PrintPrep\library` on Windows, the app's cache on Android).

## How it works

| | |
| --- | --- |
| Folder | `PrintPrep Library` with appProperty `printprepLibrary=1` (the oldest one wins if there are two) |
| Files | the original bytes, with appProperties `printprep=1` and `from=windows` or `from=android` |
| Windows code | `windows/src/PrintPrep.Core/Storage/DriveLibrary.cs` (Drive client, `DriveMediaStore`, `RoutingStore`), `windows/src/PrintPrep.App/Library/` (Google sign-in, library state), `Views/LibraryView.cs` |
| Android code | `app/src/main/java/io/printprep/app/data/SharedLibrary.kt`, `ui/LibraryScreen.kt` |

On Windows a library file is a job item whose key is `gdrive:<file id>`. It is downloaded once,
then layout, preview and printing read it like any other file. On Android, library files are
downloaded and then imported like files picked on the phone.

## One-time setup (the repository owner does this once)

Both apps have to belong to the same Google Cloud project, because `drive.file` access is per
project. Until this is done the apps build and work as before, and the library screen says sign-in
isn't set up.

1. Go to <https://console.cloud.google.com/> and create a project, e.g. **PrintPrep**.
2. **APIs & Services → Library**: enable the **Google Drive API**.
3. **Google Auth Platform** (OAuth consent screen):
   - **Branding**: app name *PrintPrep* and your support email.
   - **Audience**: *External*, then **Publish app** so it's *In production*. `drive.file` is a
     non-sensitive scope, so no Google review is needed. If the app stays in *Testing*, only the
     test users you list can sign in, and their sign-in expires after 7 days.
   - **Data access**: add the scope `.../auth/drive.file`.
4. **Clients → Create client → Desktop app**, named e.g. *PrintPrep for Windows*. Copy the client ID
   and the client secret into the GitHub repository's **Settings → Secrets and variables → Actions**
   as two new repository secrets:
   - `GOOGLE_DESKTOP_CLIENT_ID`
   - `GOOGLE_DESKTOP_CLIENT_SECRET`

   (Google treats a desktop app's secret as not really secret. The sign-in is protected by PKCE.
   It is kept out of the repository anyway.)
5. **Clients → Create client → Android**, named e.g. *PrintPrep for Android*:
   - Package name: `io.printprep.app`
   - SHA-1 certificate fingerprint: open the latest **Build APK** run on GitHub (Actions tab) and
     copy the fingerprint from the step **Show signing key fingerprint (for Google sign-in)**. It's
     the PrintPrep signing key's public fingerprint, the same for every build.

   The Android app needs no secret: Google recognises it by its package name and signing key.
6. Run **Build Windows app** again (Actions → Build Windows app → Run workflow on `main`), or push
   a change under `windows/`, so the new exe has the Desktop client built in. The Android app works
   as soon as step 5 is saved. Google can take a few minutes to pick it up.

To run a local Windows build with sign-in, set the environment variables `GOOGLE_DESKTOP_CLIENT_ID`
and `GOOGLE_DESKTOP_CLIENT_SECRET` before starting it, or build with
`-p:GoogleClientId=... -p:GoogleClientSecret=...`.
