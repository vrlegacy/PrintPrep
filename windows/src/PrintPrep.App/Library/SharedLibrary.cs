using System.IO;
using System.Net.Http;
using PrintPrep.Core.Storage;

namespace PrintPrep.App.Library;

public enum LibraryStatus { NotSetUp, SignedOut, SigningIn, Ready }

/// <summary>
/// The shared library as the app sees it: who is signed in, what is in it, and the actions on it.
/// The same Google account on the phone and on this PC sees the same files.
/// Everything is called on the UI thread; <see cref="Changed"/> fires after each change.
/// </summary>
public sealed class SharedLibrary
{
    public static readonly string CacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrintPrep", "library");

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private readonly GoogleAuth auth;
    private readonly RoutingStore store;
    private readonly Dictionary<string, Task<byte[]?>> thumbs = [];
    private DriveLibrary? drive;
    private CancellationTokenSource? signIn;

    public LibraryStatus Status { get; private set; }
    public string? Email { get; private set; }
    public IReadOnlyList<LibraryFile> Files { get; private set; } = [];
    public bool Loading { get; private set; }

    /// <summary>What went wrong last, or a note about what just happened; null when there is nothing to say.</summary>
    public string? Message { get; private set; }

    /// <summary>Uploads still running (from "Upload…" or from saving added files).</summary>
    public int Uploading { get; private set; }

    public event Action? Changed;

    public SharedLibrary(RoutingStore store)
    {
        this.store = store;
        auth = new GoogleAuth(http);
        Status = GoogleAuth.IsConfigured ? LibraryStatus.SignedOut : LibraryStatus.NotSetUp;
    }

    public bool Ready => Status == LibraryStatus.Ready;

    /// <summary>Picks up a sign-in saved on an earlier run.</summary>
    public async Task StartAsync()
    {
        if (Status == LibraryStatus.NotSetUp || !auth.LoadSaved()) return;
        Connect();
        await RefreshAsync();
    }

    public async Task SignInAsync()
    {
        if (Status != LibraryStatus.SignedOut) return;
        signIn = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        Set(LibraryStatus.SigningIn, "Finish signing in in your browser…");
        try
        {
            await auth.SignInAsync(signIn.Token);
            Connect();
            await RefreshAsync();
        }
        catch (Exception e)
        {
            Set(LibraryStatus.SignedOut, e is OperationCanceledException ? "Sign-in was cancelled." : e.Message);
        }
        finally
        {
            signIn.Dispose();
            signIn = null;
        }
    }

    public void CancelSignIn() => signIn?.Cancel();

    public async Task SignOutAsync()
    {
        await auth.SignOutAsync();
        Disconnect("Signed out. The files stay in your Google Drive.");
    }

    public async Task RefreshAsync()
    {
        if (drive == null) return;
        Loading = true;
        Message = null;
        Changed?.Invoke();
        try
        {
            Email ??= await drive.AccountEmailAsync();
            Files = await drive.ListAsync();
        }
        catch (Exception e)
        {
            Fail(e);
        }
        finally
        {
            Loading = false;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Uploads photos and PDFs from this PC. With <paramref name="skipDuplicates"/>, a file whose name
    /// and size match one already in the library isn't uploaded again. Returns the names that failed.
    /// </summary>
    public async Task<IReadOnlyList<string>> UploadAsync(IEnumerable<string> paths, bool skipDuplicates)
    {
        if (drive == null) return [];
        var list = paths.Where(p => MediaTypes.KindOf(p) != null && File.Exists(p)).ToList();
        if (skipDuplicates)
        {
            list = list.Where(p =>
            {
                var size = new FileInfo(p).Length;
                return !Files.Any(f => f.Size == size && string.Equals(f.Name, Path.GetFileName(p), StringComparison.OrdinalIgnoreCase));
            }).ToList();
        }
        if (list.Count == 0) return [];

        var problems = new List<string>();
        Uploading += list.Count;
        Changed?.Invoke();
        foreach (var path in list)
        {
            try
            {
                var result = await store.Shared!.AddFilesAsync([path]);
                if (result.Added.Count == 0) problems.Add(Path.GetFileName(path));
            }
            catch (Exception e)
            {
                problems.Add($"{Path.GetFileName(path)} ({e.Message})");
                if (e is GoogleSignInExpiredException) Fail(e);
            }
            finally
            {
                Uploading--;
                Changed?.Invoke();
            }
        }
        await RefreshAsync();
        return problems;
    }

    /// <summary>Moves files to the Drive trash, for the phone and this PC alike.</summary>
    public async Task TrashAsync(IEnumerable<LibraryFile> files)
    {
        if (drive == null) return;
        try
        {
            foreach (var f in files) await drive.TrashAsync(f.Id);
        }
        catch (Exception e)
        {
            Fail(e);
        }
        await RefreshAsync();
    }

    /// <summary>Drive's small preview of a file (cached for this run).</summary>
    public Task<byte[]?> ThumbnailAsync(LibraryFile file)
    {
        if (drive == null) return Task.FromResult<byte[]?>(null);
        if (!thumbs.TryGetValue(file.Id, out var task))
        {
            task = drive.ThumbnailAsync(file);
            thumbs[file.Id] = task;
        }
        return task;
    }

    private void Connect()
    {
        drive = new DriveLibrary(http, auth.AccessTokenAsync);
        store.Shared = new DriveMediaStore(drive, CacheDir, from: "windows");
        Status = LibraryStatus.Ready;
        Message = null;
        Changed?.Invoke();
    }

    private void Disconnect(string message)
    {
        drive = null;
        store.Shared = null;
        Email = null;
        Files = [];
        thumbs.Clear();
        Set(LibraryStatus.SignedOut, message);
    }

    private void Fail(Exception e)
    {
        if (e is GoogleSignInExpiredException)
        {
            Disconnect(e.Message);
            return;
        }
        Message = e is HttpRequestException or TaskCanceledException
            ? "Couldn't reach Google Drive. Check the internet connection and try again."
            : e.Message;
    }

    private void Set(LibraryStatus status, string? message)
    {
        Status = status;
        Message = message;
        Changed?.Invoke();
    }
}
