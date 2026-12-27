namespace NordCore.Core.Tests;

public class AppInfoTests
{
    [Fact]
    public void Version_hat_drei_Stellen()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+$", AppInfo.Version);
    }
}
