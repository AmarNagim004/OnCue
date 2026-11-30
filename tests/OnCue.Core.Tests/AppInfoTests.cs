namespace OnCue.Core.Tests;

public class AppInfoTests
{
    [Fact]
    public void Name_comes_from_build_metadata()
    {
        Assert.False(string.IsNullOrWhiteSpace(AppInfo.Name));
        Assert.Equal("OnCue", AppInfo.Name);
    }
}
