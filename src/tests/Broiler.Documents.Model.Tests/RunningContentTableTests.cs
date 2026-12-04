namespace Broiler.Documents.Model.Tests;

public sealed class RunningContentTableTests
{
    [Fact]
    public void Tables_Alone_Mark_An_Even_Band_As_Present()
    {
        var table = new DocumentTable(0, 0, [new TableRow([])]);
        var onlyEven = RunningContent.Empty
            .WithHeader(PageSelection.Even, null, tables: [table])
            .WithFooter(PageSelection.Even, null, tables: [table]);

        Assert.False(onlyEven.IsEmpty);
        Assert.True(onlyEven.HasAnyHeader);
        var running = onlyEven
            .WithHeader(PageSelection.Default, [RichTextParagraph.Plain("default header")])
            .WithFooter(PageSelection.Default, [RichTextParagraph.Plain("default footer")]);
        Assert.Empty(running.EffectiveHeader(PageSelection.Even));
        Assert.Empty(running.EffectiveFooter(PageSelection.Even));
        Assert.Same(table, Assert.Single(running.EffectiveHeaderTables(PageSelection.Even)));
        Assert.Same(table, Assert.Single(running.EffectiveFooterTables(PageSelection.Even)));
        Assert.Single(running.EffectiveHeader(PageSelection.First));
        Assert.Empty(running.WithDifferentFirstPage(true).EffectiveHeader(PageSelection.First));
    }

    [Fact]
    public void A_Linked_Running_Band_Inherits_Its_Table_Only_Content()
    {
        var table = new DocumentTable(0, 0, [new TableRow([])]);
        var previous = RunningContent.Empty.WithHeader(PageSelection.Even, null, tables: [table]);
        var next = RunningContent.Empty.WithLink(PageSelection.Even, header: true).ResolveLinks(previous);

        Assert.Same(table, Assert.Single(next.EffectiveHeaderTables(PageSelection.Even)));
        Assert.False(next.IsEmpty);
    }
}
