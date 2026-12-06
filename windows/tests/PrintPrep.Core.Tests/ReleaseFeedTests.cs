using PrintPrep.Core.Updates;

namespace PrintPrep.Core.Tests;

public class ReleaseFeedTests
{
    // Shaped like GitHub's releases list: Android and Windows releases mixed, newest first.
    private const string Releases = """
        [
          { "tag_name": "build-47", "name": "PrintPrep for Android 0.2.47 (build 47)", "draft": false, "prerelease": false,
            "html_url": "https://github.com/x/y/releases/tag/build-47",
            "assets": [ { "name": "PrintPrep-47.apk", "size": 26000000, "browser_download_url": "https://example.test/PrintPrep-47.apk" } ] },
          { "tag_name": "windows-v0.1.12", "name": "PrintPrep for Windows 0.1.12", "draft": true, "prerelease": false,
            "assets": [ { "name": "PrintPrep-Windows-0.1.12.exe", "size": 1, "browser_download_url": "https://example.test/draft.exe" } ] },
          { "tag_name": "windows-v0.1.10", "name": "PrintPrep for Windows 0.1.10", "draft": false, "prerelease": false,
            "html_url": "https://github.com/x/y/releases/tag/windows-v0.1.10",
            "assets": [ { "name": "PrintPrep-Windows-0.1.10.exe", "size": 165000000, "browser_download_url": "https://example.test/PrintPrep-Windows-0.1.10.exe" } ] },
          { "tag_name": "windows-v0.1.9", "name": "PrintPrep for Windows 0.1.9", "draft": false, "prerelease": false,
            "assets": [ { "name": "PrintPrep-Windows-0.1.9.exe", "size": 160000000, "browser_download_url": "https://example.test/PrintPrep-Windows-0.1.9.exe" } ] },
          { "tag_name": "windows-v0.1.11", "name": "PrintPrep for Windows 0.1.11", "draft": false, "prerelease": false,
            "assets": [] }
        ]
        """;

    [Fact]
    public void PicksTheNewestPublishedWindowsBuild()
    {
        // 0.1.10 beats 0.1.9 (numbers, not text); the draft 0.1.12, the 0.1.11 without an exe and Android are skipped.
        var r = ReleaseFeed.Newest(Releases);
        Assert.NotNull(r);
        Assert.Equal(new Version(0, 1, 10), r.Version);
        Assert.Equal("https://example.test/PrintPrep-Windows-0.1.10.exe", r.DownloadUrl);
        Assert.Equal(165000000, r.Size);
    }

    [Fact]
    public void OffersAnUpdateOnlyWhenNewer()
    {
        Assert.NotNull(ReleaseFeed.NewerThan(Releases, new Version(0, 1, 4, 0)));
        Assert.Null(ReleaseFeed.NewerThan(Releases, new Version(0, 1, 10, 0)));
        Assert.Null(ReleaseFeed.NewerThan(Releases, new Version(0, 1, 10)));
        Assert.Null(ReleaseFeed.NewerThan(Releases, new Version(0, 2, 0, 0)));
    }

    [Fact]
    public void NoWindowsReleasesMeansNoUpdate()
    {
        Assert.Null(ReleaseFeed.Newest("[]"));
        Assert.Null(ReleaseFeed.Newest("""[ { "tag_name": "build-3", "assets": [] } ]"""));
        Assert.Null(ReleaseFeed.Newest("""{ "message": "API rate limit exceeded" }"""));
    }
}
