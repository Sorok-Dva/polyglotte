namespace Polyglotte.Core.Tests.Config;

public class ProjectLinksTests
{
    [Fact]
    public void EveryLink_IsAbsoluteHttps_AndAllowed()
    {
        Assert.NotEmpty(ProjectLinks.All);
        foreach (var url in ProjectLinks.All)
        {
            Assert.True(Uri.TryCreate(url, UriKind.Absolute, out var uri), url);
            Assert.Equal(Uri.UriSchemeHttps, uri!.Scheme);
            Assert.True(ProjectLinks.IsAllowed(url), url);
        }
        Assert.Equal(ProjectLinks.All.Count, ProjectLinks.All.Distinct().Count());
    }

    [Fact]
    public void CallToActionUrls_AreInTheList()
    {
        string[] cta =
        [
            ProjectLinks.Contributing, ProjectLinks.NewIssue, ProjectLinks.Discord,
            ProjectLinks.GitHubSponsors, ProjectLinks.BuyMeACoffee, ProjectLinks.PayPal,
        ];
        Assert.All(cta, u => Assert.Contains(u, ProjectLinks.All));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://sorokdva.eu")]
    [InlineData("https://sorokdva.eu/evil")]
    [InlineData("https://evil.example")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("calc.exe")]
    public void ArbitraryUrls_AreRejected(string? url) => Assert.False(ProjectLinks.IsAllowed(url));
}
