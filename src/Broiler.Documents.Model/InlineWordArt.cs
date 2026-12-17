using System;
using System.Collections.Generic;
using Broiler.Graphics.Color;

namespace Broiler.Documents.Model;

/// <summary>
/// How the envelope a WordArt string is fitted to departs from its box.
/// </summary>
public enum WordArtSlant
{
    /// <summary>The envelope is the box: each line is stretched across it.</summary>
    None,

    /// <summary>
    /// Word's "slant up" (VML <c>o:spt="172"</c>): the top and bottom edges
    /// rise from left to right, each by <see cref="InlineWordArt.SlantAdjust"/>
    /// of the box's height, and the glyphs are sheared up with them.
    /// </summary>
    Up,

    /// <summary>
    /// Word's "slant down" (VML <c>o:spt="173"</c>): the edges fall from left
    /// to right instead, each by <see cref="InlineWordArt.SlantAdjust"/> of the
    /// box's height.
    /// </summary>
    Down,
}

/// <summary>
/// A WordArt string set in its line as one character: a VML <c>v:textpath</c>
/// shape that is not positioned absolutely. Word and LibreOffice import it as a
/// drawing as large as the shape and fit the string's glyphs to the shape's
/// envelope, so it is carried on an <see cref="InlineImage"/> of that size
/// (<see cref="InlineImage.WordArt"/>) that has no picture of its own: the
/// layout gives it its box, and the page draws the glyphs into the box.
/// </summary>
/// <param name="Lines">The string's lines, top to bottom; none is empty.</param>
/// <param name="FontFamily">The family the glyphs are drawn in.</param>
/// <param name="Bold">Whether the bold face is used.</param>
/// <param name="Italic">Whether the italic face is used.</param>
/// <param name="Fill">The colour that fills the glyphs.</param>
public sealed record InlineWordArt(
    IReadOnlyList<string> Lines,
    string FontFamily,
    bool Bold,
    bool Italic,
    BColor Fill)
{
    /// <summary>The envelope's departure from the box.</summary>
    public WordArtSlant Slant { get; init; }

    /// <summary>
    /// For a slanted envelope, how far each edge rises or falls across the
    /// box, as a fraction of its height. VML states it through the shape's
    /// adjust value: slant up rises by the value over 21600 (Word's default,
    /// 12000, is 0.556), slant down falls by the rest of 21600.
    /// </summary>
    public double SlantAdjust
    {
        get => _slantAdjust;
        init => _slantAdjust = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
    }

    private readonly double _slantAdjust;

    /// <summary>
    /// The point of the box (<paramref name="width"/> by <paramref name="height"/>,
    /// from its top left) that a point of the unit square maps to: <paramref name="u"/>
    /// across the envelope, <paramref name="v"/> from its top edge to its bottom.
    /// The slanted envelopes' edges are straight, so the map is affine - a
    /// vertical shear - which is how LibreOffice's Fontwork fits glyphs between
    /// two straight paths (EnhancedCustomShapeFontWork).
    /// </summary>
    public (double X, double Y) Map(double u, double v, double width, double height)
    {
        double rise = Slant == WordArtSlant.None ? 0 : SlantAdjust * height;
        double top = Slant switch
        {
            WordArtSlant.Up => rise * (1 - u),
            WordArtSlant.Down => rise * u,
            _ => 0,
        };
        return (u * width, top + v * (height - rise));
    }
}
