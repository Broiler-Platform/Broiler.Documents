using Broiler.Documents.Resources;
using Broiler.Graphics.Imaging;

namespace Broiler.Documents.Tests;

/// <summary>
/// Covers the conversion context: what an id is worth on its own, what happens
/// when a resource crosses into another conversion, and the two ways a writer's
/// request for bytes can fail.
/// </summary>
public sealed class DocumentConversionContextTests
{
    private static BImageResource Pixels(int width, int height, byte tint = 0x40) =>
        BImageResource.FromPixels(new BPixelBuffer(width, height, Fill(width, height, tint)));

    private static byte[] Fill(int width, int height, byte tint)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = tint;
            rgba[i + 1] = tint;
            rgba[i + 2] = tint;
            rgba[i + 3] = 255;
        }

        return rgba;
    }

    private static DocumentResourceRequest Request(
        BImageResource resource,
        DocumentResourceProvenance provenance = DocumentResourceProvenance.ReadFromSource,
        DocumentResourceDisposition disposition = DocumentResourceDisposition.Embedded) =>
        new(resource, provenance, disposition);

    [Fact]
    public void An_Id_Alone_Does_Not_Authorize_Anything()
    {
        // The property the whole design rests on. An entry is bound to the
        // payload it was approved for, so presenting a real id with different
        // bytes borrows nothing.
        var builder = new DocumentConversionContextBuilder(DocumentResourcePolicy.AllowOwnDocuments);
        BImageResource approved = Pixels(4, 4, 0x10);
        DocumentResourceEntry entry = builder.Admit(Request(approved));
        DocumentConversionContext context = builder.Build();

        Assert.True(context.IsAllowed(entry.Id, DocumentResourceOperations.ByteTransfer, approved));
        Assert.False(context.IsAllowed(entry.Id, DocumentResourceOperations.ByteTransfer, Pixels(4, 4, 0x20)));
        Assert.Contains("not the one that was approved", context.ExplainDenial(
            entry.Id,
            DocumentResourceOperations.ByteTransfer,
            Pixels(4, 4, 0x20)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_Byte_Gate_Preserves_Binding_And_Permission_Diagnostics()
    {
        var builder = new DocumentConversionContextBuilder(DocumentResourcePolicy.AllowOwnDocuments);
        BImageResource approved = Pixels(2, 2, 20);
        DocumentResourceEntry entry = builder.Admit(Request(approved));
        DocumentConversionContext context = builder.Build();
        var replacement = new InlineImage(Pixels(2, 2, 30)).WithResourceId(entry.Id);

        Assert.False(DocumentResourceGate.TryTakeEncodedBytes(replacement, context,
            DocumentResourceOperations.None, out _, out _, out string? mismatch));
        Assert.Contains("not the one that was approved", mismatch);

        Assert.False(DocumentResourceGate.TryTakeEncodedBytes(new InlineImage(approved).WithResourceId(entry.Id), context,
            DocumentResourceOperations.None, out _, out _, out string? forbidden));
        Assert.Contains("is not permitted", forbidden);
    }

    [Fact]
    public void An_Id_From_Another_Conversion_Matches_Nothing()
    {
        // What makes "authorization never transfers automatically" a property of
        // the type rather than a rule to remember: paste a picture into another
        // document and its id names nothing there.
        BImageResource resource = Pixels(3, 3);

        var first = new DocumentConversionContextBuilder(DocumentResourcePolicy.AllowOwnDocuments);
        DocumentResourceEntry entry = first.Admit(Request(resource));

        var second = new DocumentConversionContextBuilder(DocumentResourcePolicy.AllowOwnDocuments);
        second.Admit(Request(resource));
        DocumentConversionContext destination = second.Build();

        Assert.False(destination.IsAllowed(entry.Id, DocumentResourceOperations.ByteTransfer, resource));
        Assert.Contains("no entry for", destination.ExplainDenial(
            entry.Id,
            DocumentResourceOperations.ByteTransfer,
            resource), StringComparison.Ordinal);
    }

    [Fact]
    public void The_Same_Payload_Is_Admitted_Once()
    {
        var builder = new DocumentConversionContextBuilder(DocumentResourcePolicy.AllowOwnDocuments);

        DocumentResourceEntry first = builder.Admit(Request(Pixels(5, 5)));
        DocumentResourceEntry second = builder.Admit(Request(Pixels(5, 5)));

        Assert.Equal(first.Id, second.Id);
        Assert.Single(builder.Build().Entries);
    }

    [Fact]
    public void Admission_Reuses_Only_An_Identical_Request_Context()
    {
        BImageResource picture = Pixels(2, 2);
        var policy = new RecordingPolicy();
        var builder = new DocumentConversionContextBuilder(policy);
        var request = new DocumentResourceRequest(picture, DocumentResourceProvenance.ReadFromSource,
            DocumentResourceDisposition.Embedded, "figure", "ODT");
        DocumentResourceEntry first = builder.Admit(request);

        Assert.Same(first, builder.Admit(new DocumentResourceRequest(Pixels(2, 2),
            request.Provenance, request.Disposition, request.Name, request.SourceFormat)));
        Assert.NotEqual(first.Id, builder.Admit(new DocumentResourceRequest(picture,
            request.Provenance, request.Disposition, "chart", request.SourceFormat)).Id);
        Assert.NotEqual(first.Id, builder.Admit(new DocumentResourceRequest(picture,
            request.Provenance, request.Disposition, request.Name, "DOCX")).Id);
        Assert.NotEqual(first.Id, builder.Admit(new DocumentResourceRequest(picture,
            DocumentResourceProvenance.CallerSupplied, request.Disposition, request.Name, request.SourceFormat)).Id);
        Assert.NotEqual(first.Id, builder.Admit(new DocumentResourceRequest(picture,
            request.Provenance, DocumentResourceDisposition.Linked, request.Name, request.SourceFormat)).Id);
        Assert.Equal(5, policy.Calls);
    }

    [Fact]
    public void Rekey_Consults_The_Policy_Without_Replacing_An_Existing_Admission()
    {
        var policy = new RecordingPolicy();
        var builder = new DocumentConversionContextBuilder(policy);
        DocumentResourceRequest request = Request(Pixels(2, 2));
        DocumentResourceEntry original = builder.Admit(request);

        Assert.NotEqual(original.Id, builder.Rekey(request).Id);
        Assert.Same(original, builder.Admit(request));
        Assert.Equal(2, policy.Calls);
    }

    private sealed class RecordingPolicy : DocumentResourcePolicy
    {
        public int Calls { get; private set; }

        public override DocumentResourceDecision Decide(DocumentResourceRequest request)
        {
            Calls++;
            return new DocumentResourceDecision(DocumentResourceOperations.SemanticProjection);
        }
    }

    [Fact]
    public void Unknown_Provenance_Denies_Even_Under_A_Permissive_Policy()
    {
        var builder = new DocumentConversionContextBuilder(DocumentResourcePolicy.AllowOwnDocuments);

        DocumentResourceEntry entry = builder.Admit(
            Request(Pixels(2, 2), DocumentResourceProvenance.Unknown));

        Assert.Equal(DocumentResourceOperations.None, entry.Permitted);
    }

    [Fact]
    public void Reading_Into_The_Model_Is_Not_Permission_To_Write()
    {
        // The roadmap's asymmetry, which is why the read default is not the write
        // default: acceptance by a reader grants no later writer authorization.
        var builder = new DocumentConversionContextBuilder(DocumentResourcePolicy.Default);
        DocumentResourceEntry entry = builder.Admit(Request(Pixels(2, 2)));

        Assert.True(entry.Allows(DocumentResourceOperations.ExtractToModel));
        Assert.False(entry.Allows(DocumentResourceOperations.ByteTransfer));
        Assert.False(entry.Allows(DocumentResourceOperations.Redistribute));
    }

    [Fact]
    public void An_Empty_Context_Permits_Nothing()
    {
        BImageResource resource = Pixels(2, 2);
        var id = new DocumentResourceId("somewhere", "1");

        Assert.False(DocumentConversionContext.Empty.IsAllowed(
            id,
            DocumentResourceOperations.SemanticProjection,
            resource));
    }

    [Fact]
    public void A_Continued_Context_Keeps_Its_Ids_And_Mints_Past_Them()
    {
        // An edit is one conversion with two sources of resources. Re-minting
        // would invalidate every image already in the model to admit one.
        var first = new DocumentConversionContextBuilder(DocumentResourcePolicy.AllowOwnDocuments);
        DocumentResourceRequest request = Request(Pixels(6, 6, 0x11));
        DocumentResourceEntry original = first.Admit(request);
        DocumentConversionContext context = first.Build();

        var policy = new RecordingPolicy();
        DocumentConversionContextBuilder continued = DocumentConversionContextBuilder.Continuing(context, policy);
        DocumentResourceEntry added = continued.Admit(request);
        DocumentConversionContext combined = continued.Build();

        Assert.Equal(context.Namespace, combined.Namespace);
        Assert.NotEqual(original.Id, added.Id);
        Assert.True(combined.TryGetEntry(original.Id, out DocumentResourceEntry? retained));
        Assert.Same(original, retained);
        Assert.True(combined.TryGetEntry(added.Id, out _));
        Assert.Equal(2, combined.Entries.Count);
        Assert.Equal(1, policy.Calls);
    }

    [Fact]
    public void The_Gate_Tells_A_Refusal_Apart_From_An_Absent_Encoding()
    {
        // Both drop the picture and only one is about permission. A host that
        // cannot tell them apart cannot fix either.
        var builder = new DocumentConversionContextBuilder(DocumentResourcePolicy.AllowOwnDocuments);
        InlineImage decoded = builder.AdmitImage(
            new InlineImage(Pixels(4, 4)),
            DocumentResourceProvenance.ReadFromSource,
            DocumentResourceDisposition.Embedded);
        DocumentConversionContext permitted = builder.Build();

        Assert.False(DocumentResourceGate.TryTakeEncodedBytes(
            decoded,
            permitted,
            DocumentResourceOperations.ByteTransfer,
            out _,
            out _,
            out string? noEncoding));
        Assert.Contains("decoded samples", noEncoding!, StringComparison.Ordinal);

        var unadmitted = new InlineImage(Pixels(4, 4));
        Assert.False(DocumentResourceGate.TryTakeEncodedBytes(
            unadmitted,
            permitted,
            DocumentResourceOperations.ByteTransfer,
            out _,
            out _,
            out string? refused));
        Assert.Contains("no context id", refused!, StringComparison.Ordinal);
    }

    [Fact]
    public void An_Image_Resolves_Its_Display_Size_From_The_Resource()
    {
        // 96 pixels per inch into 72 points per inch: a 96-pixel picture is one
        // inch, which is 72 points.
        var auto = new InlineImage(Pixels(96, 48));
        Assert.True(auto.TryGetDisplaySize(out double width, out double height));
        Assert.Equal(72, width, 3);
        Assert.Equal(36, height, 3);

        // One stated dimension keeps the intrinsic aspect ratio.
        InlineImage half = auto.WithSize(36, null);
        Assert.True(half.TryGetDisplaySize(out double halfWidth, out double halfHeight));
        Assert.Equal(36, halfWidth, 3);
        Assert.Equal(18, halfHeight, 3);
    }

    [Fact]
    public void An_Image_Resolves_Only_Positive_Finite_Inferred_Extents()
    {
        var image = new InlineImage(Pixels(4, 2));
        double given = double.MaxValue;
        Assert.True(image.WithSize(given, null).TryGetDisplaySize(out double width, out double height));
        Assert.Equal(given, width);
        Assert.Equal(given / 2, height);

        Assert.False(image.WithSize(null, given).TryGetDisplaySize(out width, out height));
        Assert.Equal(0, width);
        Assert.Equal(0, height);
        Assert.False(image.WithSize(double.Epsilon, null).TryGetDisplaySize(out _, out _));
    }

    [Fact]
    public void An_Unplaceable_Image_Reports_Rather_Than_Defaulting()
    {
        // Bytes no codec recognizes: the picture is still carried, and the size
        // question has no answer rather than a made-up one.
        var image = new InlineImage(
            new byte[] { 9, 9, 9, 9 },
            "application/octet-stream",
            0,
            0);

        Assert.False(image.TryGetDisplaySize(out _, out _));
        Assert.False(image.HasExplicitSize);
    }

    [Fact]
    public void A_Dimension_Is_Positive_Finite_Or_Absent()
    {
        BImageResource resource = Pixels(2, 2);

        Assert.Throws<ArgumentOutOfRangeException>(() => new InlineImage(resource, width: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InlineImage(resource, width: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InlineImage(resource, height: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new InlineImage(resource, height: double.PositiveInfinity));
    }
}
