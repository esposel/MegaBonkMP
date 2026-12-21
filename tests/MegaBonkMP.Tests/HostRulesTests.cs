using Xunit;

namespace MegaBonkMP.Tests;

public sealed class HostRulesTests
{
    [Fact]
    public void KickCanReturnAfterLeavingAndBanCannot()
    {
        var rules = new HostRules();
        Assert.True(rules.Moderate(1, 2, false));
        Assert.True(rules.Moderate(1, 3, true));
        Assert.False(rules.Moderate(1, 1, true));
        Assert.Equal(2, HostRules.Against(rules.Publish(), 3));
        Assert.Equal(1, HostRules.Against(rules.Publish(), 2));

        rules.ReleaseKicks(new[] { 1UL, 3UL });
        Assert.False(rules.Blocks(2));
        Assert.True(rules.Blocks(3));
        Assert.Equal(0, HostRules.Against(rules.Publish(), 2));
    }
}