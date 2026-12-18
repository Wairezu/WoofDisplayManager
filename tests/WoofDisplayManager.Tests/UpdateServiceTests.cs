using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class UpdateServiceTests
{
    [Theory]
    [InlineData("0.1.1", "0.2.0", true)]
    [InlineData("0.2.0", "v0.2.1", true)]
    [InlineData("v0.2.0", "0.2.0", false)]
    [InlineData("0.3.0", "0.2.9", false)]
    [InlineData("0.9.9", "1.0.0", true)]
    public void IsNewerVersion_ComparesSemanticVersionsAccurately(string current, string candidate, bool expected)
    {
        Assert.Equal(expected, UpdateService.IsNewerVersion(current, candidate));
    }

    [Fact]
    public void ParseReleaseJson_SelectsWinX64ZipAssetAndDetectsUpdate()
    {
        const string sampleJson = """
            {
              "tag_name": "v0.2.0",
              "html_url": "https://github.com/Wairezu/WoofDisplayManager/releases/tag/v0.2.0",
              "body": "## [0.2.0] - Auto-Updater",
              "assets": [
                {
                  "name": "checksums.txt",
                  "browser_download_url": "https://example.com/checksums.txt"
                },
                {
                  "name": "WoofDisplayManager-win-x64.zip",
                  "browser_download_url": "https://example.com/WoofDisplayManager-win-x64.zip"
                }
              ]
            }
            """;

        var result = UpdateService.ParseReleaseJson(sampleJson, "0.1.1");

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("0.1.1", result.CurrentVersion);
        Assert.Equal("0.2.0", result.LatestVersion);
        Assert.Equal("https://example.com/WoofDisplayManager-win-x64.zip", result.DownloadUrl);
        Assert.Contains("Auto-Updater", result.ReleaseNotes);

        var upToDate = UpdateService.ParseReleaseJson(sampleJson, "0.2.0");
        Assert.False(upToDate.IsUpdateAvailable);
    }

    [Fact]
    public void BuildWindowsUpdaterScript_WaitsForPidCopiesAndRelaunches()
    {
        string script = UpdateService.BuildWindowsUpdaterScript(
            12345,
            @"C:\Temp\payload",
            @"C:\Apps\WoofDisplayManager",
            @"C:\Apps\WoofDisplayManager\WoofDisplayManager.exe",
            @"C:\Temp\staging");

        Assert.Contains("set PID=12345", script);
        Assert.Contains("robocopy \"C:\\Temp\\payload\" \"C:\\Apps\\WoofDisplayManager\"", script);
        Assert.Contains("start \"\" \"C:\\Apps\\WoofDisplayManager\\WoofDisplayManager.exe\"", script);
        Assert.Contains("rmdir /S /Q \"C:\\Temp\\staging\"", script);
    }

    [Theory]
    [InlineData("0.6.0", "", true)]
    [InlineData("0.6.0", "0.5.0", true)]
    [InlineData("0.6.0", "v0.5.9", true)]
    [InlineData("0.6.0", "0.6.0", false)]
    [InlineData("0.6.0", "0.7.0", false)]
    [InlineData("0.0.0", "", false)]
    public void ShouldShowPatchNotesModal_TriggersOnlyWhenVersionIsNewerOrUnseen(
        string currentVersion, string lastSeenVersion, bool expectedShow)
    {
        Assert.Equal(expectedShow, UpdateService.ShouldShowPatchNotesModal(currentVersion, lastSeenVersion));
    }
}
