using Xunit;

namespace MegaBonkMP.Tests;

public sealed class ModReleaseTests
{
    [Fact]
    public void NewerBuildReplacesTheRunningOne()
    {
        Assert.True(ModRelease.Newer("1.02", "1.03"));
        Assert.False(ModRelease.Newer("1.02", "1.02"));
        Assert.False(ModRelease.Newer("1.03", "1.02"));
        Assert.False(ModRelease.Newer("1.02", "nope"));
    }

    [Fact]
    public void ManifestRequiresAVersionAndAFullHash()
    {
        string hash = new string('A', 64);
        Assert.True(ModRelease.TryRead($"{{\"version\":\"1.03\",\"sha256\":\"{hash}\"}}", out string version, out string sha));
        Assert.Equal("1.03", version);
        Assert.Equal(hash, sha);
        Assert.False(ModRelease.TryRead("{\"version\":\"1.03\",\"sha256\":\"abc\"}", out _, out _));
        Assert.False(ModRelease.TryRead($"{{\"version\":\"1.04\",\"sha256\":\"{hash}\"", out _, out _));
        Assert.False(ModRelease.TryRead($"{{\"version\":1.04,\"sha256\":\"{hash}\"}}", out _, out _));
    }
}
