using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PrintPrep.Core.Storage;

namespace PrintPrep.Core.Tests;

public class DriveLibraryTests
{
    /// <summary>A pretend Google Drive: answers each request from a queue of canned responses and records it.</summary>
    private sealed class FakeDrive : HttpMessageHandler
    {
        public readonly List<(HttpMethod Method, string Url, string? Body, string? Auth)> Requests = [];
        private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> answers = new();

        public FakeDrive Then(string json, HttpStatusCode status = HttpStatusCode.OK)
        {
            answers.Enqueue(_ => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            return this;
        }

        public FakeDrive Then(Func<HttpRequestMessage, HttpResponseMessage> answer)
        {
            answers.Enqueue(answer);
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.Method, request.RequestUri!.ToString(), body, request.Headers.Authorization?.ToString()));
            return answers.Dequeue()(request);
        }
    }

    private static DriveLibrary Library(FakeDrive fake) =>
        new(new HttpClient(fake), _ => Task.FromResult("token-1"));

    private const string File1 = """
        {"id":"f1","name":"beach.jpg","mimeType":"image/jpeg","size":"2048","createdTime":"2026-11-30T10:00:00Z",
         "thumbnailLink":"https://lh3.example/t1","appProperties":{"printprep":"1","from":"android"}}
        """;

    [Fact]
    public async Task FindsTheExistingLibraryFolder()
    {
        var fake = new FakeDrive().Then("""{"files":[{"id":"folder-old"},{"id":"folder-new"}]}""");
        var lib = Library(fake);

        Assert.Equal("folder-old", await lib.FolderIdAsync());
        Assert.Equal("folder-old", await lib.FolderIdAsync());
        Assert.Single(fake.Requests);
        var url = Uri.UnescapeDataString(fake.Requests[0].Url);
        Assert.Contains("appProperties has { key='printprepLibrary' and value='1' }", url);
        Assert.Contains("orderBy=createdTime", url);
        Assert.Equal("Bearer token-1", fake.Requests[0].Auth);
    }

    [Fact]
    public async Task CreatesTheFolderTheFirstTime()
    {
        var fake = new FakeDrive().Then("""{"files":[]}""").Then("""{"id":"folder-1"}""");
        Assert.Equal("folder-1", await Library(fake).FolderIdAsync());

        var create = fake.Requests[1];
        Assert.Equal(HttpMethod.Post, create.Method);
        var body = JsonNode.Parse(create.Body!)!;
        Assert.Equal(DriveLibrary.FolderName, body["name"]!.GetValue<string>());
        Assert.Equal("application/vnd.google-apps.folder", body["mimeType"]!.GetValue<string>());
        Assert.Equal("1", body["appProperties"]!["printprepLibrary"]!.GetValue<string>());
    }

    [Fact]
    public async Task ListsEveryPage()
    {
        var fake = new FakeDrive()
            .Then("""{"files":[{"id":"folder-1"}]}""")
            .Then($$"""{"nextPageToken":"p2","files":[{{File1}}]}""")
            .Then("""{"files":[{"id":"f2","name":"form.pdf","mimeType":"application/pdf"}]}""");
        var files = await Library(fake).ListAsync();

        Assert.Equal(2, files.Count);
        var photo = files[0];
        Assert.Equal("beach.jpg", photo.Name);
        Assert.Equal(2048, photo.Size);
        Assert.Equal(MediaKind.Image, photo.Kind);
        Assert.Equal("android", photo.From);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero), photo.Created);
        Assert.Equal(MediaKind.Pdf, files[1].Kind);
        Assert.Null(files[1].Size);
        Assert.Contains("'folder-1' in parents and trashed=false", Uri.UnescapeDataString(fake.Requests[1].Url));
        Assert.Contains("pageToken=p2", fake.Requests[2].Url);
    }

    [Fact]
    public async Task UploadsTheOriginalBytesInTwoSteps()
    {
        var fake = new FakeDrive()
            .Then("""{"files":[{"id":"folder-1"}]}""")
            .Then(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK);
                r.Headers.Location = new Uri("https://upload.example/session-1");
                return r;
            })
            .Then(File1);
        var bytes = new byte[] { 1, 2, 3, 4 };
        var file = await Library(fake).UploadAsync(new MemoryStream(bytes), "beach.jpg", "image/jpeg", "windows");

        Assert.Equal("f1", file.Id);
        var start = fake.Requests[1];
        Assert.Contains("uploadType=resumable", start.Url);
        var meta = JsonNode.Parse(start.Body!)!;
        Assert.Equal("folder-1", meta["parents"]![0]!.GetValue<string>());
        Assert.Equal("windows", meta["appProperties"]!["from"]!.GetValue<string>());
        Assert.Equal("1", meta["appProperties"]!["printprep"]!.GetValue<string>());
        Assert.Equal(HttpMethod.Put, fake.Requests[2].Method);
        Assert.Equal("https://upload.example/session-1", fake.Requests[2].Url);
        Assert.Equal(Encoding.UTF8.GetString(bytes), fake.Requests[2].Body);
    }

    [Fact]
    public async Task ErrorsCarryDrivesMessage()
    {
        var fake = new FakeDrive().Then("""{"error":{"code":403,"message":"Rate limit exceeded"}}""", HttpStatusCode.Forbidden);
        var e = await Assert.ThrowsAsync<DriveException>(() => Library(fake).FolderIdAsync());
        Assert.Equal(HttpStatusCode.Forbidden, e.Status);
        Assert.Contains("Rate limit exceeded", e.Message);
    }

    [Fact]
    public async Task TrashingMovesToTheTrash()
    {
        var fake = new FakeDrive().Then("""{"id":"f1"}""");
        await Library(fake).TrashAsync("f1");
        Assert.Equal(HttpMethod.Patch, fake.Requests[0].Method);
        Assert.Contains("/files/f1", fake.Requests[0].Url);
        Assert.True(JsonNode.Parse(fake.Requests[0].Body!)!["trashed"]!.GetValue<bool>());
    }

    [Fact]
    public async Task StoreDownloadsOnceThenReadsTheCache()
    {
        var dir = Path.Combine(Path.GetTempPath(), "printprep-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var fake = new FakeDrive().Then(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([9, 8, 7]) });
            var store = new DriveMediaStore(Library(fake), dir, "windows");

            for (var i = 0; i < 2; i++)
            {
                await using var s = await store.OpenAsync("gdrive:f1");
                var buffer = new MemoryStream();
                await s.CopyToAsync(buffer);
                Assert.Equal(new byte[] { 9, 8, 7 }, buffer.ToArray());
            }
            Assert.Single(fake.Requests);
            Assert.Contains("/files/f1?alt=media", fake.Requests[0].Url);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task RoutingSendsLibraryKeysToDriveAndPathsToThisPc()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, [5]);
            var routing = new RoutingStore(new LocalFileStore());
            await using (var local = await routing.OpenAsync(path)) Assert.Equal(5, local.ReadByte());
            await Assert.ThrowsAsync<InvalidOperationException>(() => routing.OpenAsync("gdrive:f1"));
            Assert.True(DriveMediaStore.Owns("gdrive:f1"));
            Assert.False(DriveMediaStore.Owns(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("a.JPG", "image/jpeg")]
    [InlineData("b.pdf", "application/pdf")]
    [InlineData("c.heic", "image/heic")]
    public void MimeTypesFromExtensions(string name, string mime) => Assert.Equal(mime, DriveMediaStore.MimeOf(name));
}
