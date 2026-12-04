using Broiler.Documents.Resources;

namespace Broiler.Documents.Tests;

public sealed class GeneratedImageBudgetTests
{
    [Fact]
    public void Rejected_Sizes_Do_Not_Consume_The_Count_Or_Byte_Allowance()
    {
        var budget = new GeneratedImageBudget(new DocumentLimits(maxDocumentBytes: 10, maxBinBytes: 5), maxCount: 2);

        Assert.False(budget.TryReserve(-1));
        Assert.False(budget.TryReserve(6));
        Assert.True(budget.TryReserve(5));
        Assert.True(budget.TryReserve(5));
    }

    [Fact]
    public void The_Cumulative_Byte_Limit_Accepts_The_Exact_Remaining_Bytes()
    {
        var budget = new GeneratedImageBudget(new DocumentLimits(maxDocumentBytes: 10, maxBinBytes: 6));

        Assert.True(budget.TryReserve(6));
        Assert.False(budget.TryReserve(5));
        Assert.True(budget.TryReserve(4));
        Assert.False(budget.TryReserve(1));
    }

    [Fact]
    public void Each_Budget_Has_Its_Own_Default_Count_Allowance()
    {
        var budget = new GeneratedImageBudget(DocumentLimits.Default);
        for (int i = 0; i < 512; i++)
            Assert.True(budget.TryReserve(1));
        Assert.False(budget.TryReserve(1));

        var next = new GeneratedImageBudget(DocumentLimits.Default);
        Assert.True(next.TryReserve(1));
    }
}
