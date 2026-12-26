namespace Broiler.Documents.Pagination.Tests;

public sealed class DocumentLayoutEastAsianFontTests
{
    [Theory]
    [InlineData("ab", "--")]
    [InlineData("日本", "AA")]
    [InlineData("a 日 b", "--AA-")]
    [InlineData(" 日", "-A")]
    [InlineData("日。a", "AA-")]
    [InlineData("日,", "A-")]
    public void Weak_Characters_Belong_To_The_Script_Before_Them(string text, string expected)
    {
        // Writer's script portions: spaces and CJK punctuation are weak and
        // join the portion before them; ASCII punctuation is Latin.
        Assert.Equal(expected, string.Concat(WriterScript.EastAsianPositions(text).Select(asian => asian ? 'A' : '-')));
    }

    [Fact]
    public void Sets_East_Asian_Text_In_The_Runs_East_Asian_Font()
    {
        InlineStyle style = InlineStyle.Default with { FontFamily = "Latin Face", EastAsianFontFamily = "Asian Face" };
        using var images = new ImageStore();
        var document = RichTextDocument.FromParagraphs([RichTextParagraph.Create("ab 日本 cd", style)]);
        var page = new DocumentPageBox(612, 792, 72, 72, 72, 72);
        var line = Assert.Single(new DocumentLayout(new LayoutSettings(), images).Layout(document, page).Pages[0].Lines);

        Assert.Equal("Latin Face", Assert.Single(line.Pieces, piece => piece.Text.Contains('a')).Font.FamilyName);
        Assert.Equal("Latin Face", Assert.Single(line.Pieces, piece => piece.Text.Contains('d')).Font.FamilyName);
        LayoutPiece asian = Assert.Single(line.Pieces, piece => piece.Text.Contains('日'));
        Assert.Equal("Asian Face", asian.Font.FamilyName);
        Assert.True(asian.EastAsianFont);
    }
}
