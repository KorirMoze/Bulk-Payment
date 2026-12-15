using PayRail.Domain.Common;

namespace PayRail.Domain.Tests;

public sealed class DeterministicIdTests
{
    [Fact]
    public void Same_key_yields_same_id()
    {
        Assert.Equal(DeterministicId.Create("a:b"), DeterministicId.Create("a:b"));
        Assert.NotEqual(DeterministicId.Create("a:b"), DeterministicId.Create("a:c"));
    }

    [Fact]
    public void Sets_rfc9562_version_8_and_variant_bits()
    {
        var text = DeterministicId.Create("batch:chunk:0").ToString("D");

        Assert.Equal('8', text[14]);
        Assert.Contains(text[19], "89ab");
    }

    [Fact]
    public void Uses_documented_key_formats()
    {
        var batchId = Guid.Parse("0b6c7b8e-2f6a-4a51-9c84-0f3b5c0d9e11");
        var itemId = DeterministicId.ForPayoutItem(batchId, 7);

        Assert.Equal(DeterministicId.Create($"{batchId:D}:chunk:3"), DeterministicId.ForChunk(batchId, 3));
        Assert.Equal(DeterministicId.Create($"{batchId:D}:item:7"), itemId);
        Assert.Equal(DeterministicId.Create($"{batchId:D}:item:7:payout-requested"), DeterministicId.ForPayoutRequested(batchId, 7));
        Assert.Equal(DeterministicId.Create($"{itemId:D}:succeeded"), DeterministicId.ForPayoutSucceeded(itemId));
        Assert.Equal(DeterministicId.Create($"{itemId:D}:failed"), DeterministicId.ForPayoutFailed(itemId));
    }
}
