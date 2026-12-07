using EpiphyllumModLoader.Core.Migoto;
using Xunit;

namespace EpiphyllumModLoader.Core.Tests;

/// <summary>Reading the address in the Settings field, and the release GitHub describes for it.</summary>
public class GitHubReleaseTests
{
    [Theory]
    [InlineData("https://github.com/SpectrumQT/XXMI-Libs-Package")]
    [InlineData("  https://github.com/SpectrumQT/XXMI-Libs-Package/  ")]
    [InlineData("http://www.github.com/SpectrumQT/XXMI-Libs-Package.git")]
    [InlineData("github.com/SpectrumQT/XXMI-Libs-Package/releases")]
    [InlineData("https://github.com/SpectrumQT/XXMI-Libs-Package/releases/latest")]
    public void A_repository_address_means_its_latest_release(string text)
    {
        var address = ReleaseAddress.Parse(text)!;

        Assert.Equal("SpectrumQT/XXMI-Libs-Package", address.Name);
        Assert.Null(address.Tag);
        Assert.Equal("https://api.github.com/repos/SpectrumQT/XXMI-Libs-Package/releases/latest", address.ApiUrl);
    }

    [Fact]
    public void A_release_pages_address_means_that_release()
    {
        var address = ReleaseAddress.Parse("https://github.com/SpectrumQT/XXMI-Libs-Package/releases/tag/v1.2.3")!;

        Assert.Equal("v1.2.3", address.Tag);
        Assert.Equal("https://api.github.com/repos/SpectrumQT/XXMI-Libs-Package/releases/tags/v1.2.3", address.ApiUrl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XXMI")]
    [InlineData("https://github.com/SpectrumQT")]
    [InlineData("https://gitlab.com/someone/project")]
    [InlineData("https://github.com.example.org/someone/project")]
    [InlineData("https://example.org/github.com/someone/project")]
    [InlineData("https://github.com/someone/project/issues/4")]
    [InlineData("https://github.com/someone/../releases")]
    [InlineData("https://github.com/someone/project?tab=readme")]
    public void Anything_else_is_not_an_address(string? text) => Assert.Null(ReleaseAddress.Parse(text));

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("https://github.com/SpectrumQT/XXMI-Libs-Package", null)]
    [InlineData(" https://GitHub.com/spectrumqt/xxmi-libs-package/ ", null)]
    [InlineData(" https://github.com/someone/fork ", "https://github.com/someone/fork")]
    [InlineData("https://github.com/SpectrumQT/XXMI-Libs-Package/releases/tag/v1.2.3",
        "https://github.com/SpectrumQT/XXMI-Libs-Package/releases/tag/v1.2.3")]
    public void Only_an_address_other_than_the_default_is_remembered(string? typed, string? stored) =>
        Assert.Equal(stored, EpiphyllumModLoader.App.ViewModels.MainWindowViewModel.StoredSource(typed));

    [Fact]
    public void A_release_lists_its_tag_and_its_downloadable_files()
    {
        var release = Release.Parse("""
            {
              "tag_name": "v1.4.4",
              "assets": [
                { "name": "Manifest.json", "size": 563, "digest": null,
                  "browser_download_url": "https://github.com/o/r/releases/download/v1.4.4/Manifest.json" },
                { "name": "PACKAGE.zip", "size": 3775074, "digest": "sha256:ABCDEF",
                  "browser_download_url": "https://github.com/o/r/releases/download/v1.4.4/PACKAGE.zip" },
                { "name": "plain.zip", "size": 1, "browser_download_url": "http://example.org/plain.zip" },
                { "size": 1 }
              ]
            }
            """)!;

        Assert.Equal("v1.4.4", release.Tag);
        Assert.Equal(new[] { "Manifest.json", "PACKAGE.zip" }, System.Linq.Enumerable.Select(release.Assets, a => a.Name));
        Assert.Null(release.Assets[0].Sha256);
        Assert.Equal("abcdef", release.Assets[1].Sha256);
        Assert.Equal(3775074, release.Assets[1].Size);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"message\":\"Not Found\"}")]
    public void What_is_not_a_release_reads_as_none(string json) => Assert.Null(Release.Parse(json));
}
