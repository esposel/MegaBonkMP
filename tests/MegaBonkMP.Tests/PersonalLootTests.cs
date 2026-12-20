using Xunit;

namespace MegaBonkMP.Tests;

public sealed class PersonalLootTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void EveryoneCanOpenTheSameChestExactlyOnce(int count)
    {
        var ledger = new PersonalLoot();
        for (ulong id = 1; id <= (ulong)count; id++)
            Assert.True(ledger.Reserve(id, 42, true));
        for (ulong id = 1; id <= (ulong)count; id++)
            Assert.False(ledger.Reserve(id, 42, true));
    }

    [Fact]
    public void FailedPaymentOrCancelledInteractionDoesNotConsumeChest()
    {
        var ledger = new PersonalLoot();
        Assert.False(ledger.Reserve(1, 9, false));
        Assert.True(ledger.Reserve(2, 9, true));
        Assert.True(ledger.Reserve(1, 9, true));
        ledger.Cancel(1, 9);
        Assert.True(ledger.Reserve(1, 9, true));
        Assert.False(ledger.Reserve(2, 9, true));
    }

    [Fact]
    public void IndependentNativeWalletsAndPriceCurves()
    {
        var ledger = new PersonalLoot();
        // Stand-ins for the per-process game's payment and price callbacks.
        int[] wallet = { 30, 10 }, price = { 10, 10 };
        bool Buy(int index, uint chest)
        {
            if (!ledger.Reserve((ulong)index, chest, wallet[index] >= price[index])) return false;
            wallet[index] -= price[index];
            price[index] += 5;
            return true;
        }
        Assert.True(Buy(0, 1));
        Assert.True(Buy(0, 2));
        Assert.False(Buy(0, 3));
        Assert.True(Buy(1, 1));
        Assert.Equal(new[] { 5, 0 }, wallet);
        Assert.Equal(new[] { 20, 15 }, price);
    }

    [Fact]
    public void MagnetAndRetransmissionsOnlyAffectLocalCopies()
    {
        var ledger = new PersonalLoot();
        var drops = new HashSet<uint>[] { new(), new(), new(), new() };
        foreach (uint id in new uint[] { 21, 19, 19, 20, 21 })
            for (int owner = 0; owner < drops.Length; owner++)
                if (ledger.Receive((ulong)owner, id)) Assert.True(drops[owner].Add(id));
        drops[0].Clear(); // local magnet
        Assert.False(ledger.Receive(0, 21));
        Assert.Empty(drops[0]);
        Assert.All(drops.Skip(1), local => Assert.Equal(3, local.Count));
    }

    [Fact]
    public void StageChangeAllowsReusingNetworkIds()
    {
        var first = new PersonalLoot();
        var second = new PersonalLoot();
        Assert.True(first.Receive(1, 1));
        Assert.True(second.Receive(1, 1));
        Assert.False(second.Receive(1, 0));
    }

    [Fact]
    public void ChoiceCannotRenewProtectionByRepeatingOpen()
    {
        var t = new ChoiceTimer();
        t.Set(1, true, 10);
        t.Set(1, true, 18);
        t.Set(2, true, 18);
        Assert.Equal(1, t.Remaining(1, 24));
        Assert.Equal(0, t.Remaining(1, 25));
        Assert.True(t.Open(1));
        Assert.Equal(8, t.Remaining(2, 25));
        t.Set(2, false, 26);
        Assert.False(t.Open(2));
        Assert.Equal(0, t.Remaining(2, 26));
        t.Clear();
        Assert.False(t.Open(1));
    }
}
