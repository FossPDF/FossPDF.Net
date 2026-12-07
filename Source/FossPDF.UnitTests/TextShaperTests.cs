using System.Linq;
using FluentAssertions;
using FossPDF.Drawing;
using FossPDF.Fluent;
using FossPDF.Infrastructure;
using NUnit.Framework;

namespace FossPDF.UnitTests
{
    [TestFixture]
    public class TextShaperTests
    {
        private static TextShapingResult Shape(string text, float letterSpacing)
        {
            var style = TextStyle.Default.LetterSpacing(letterSpacing).ApplyGlobalStyle();
            var fontManager = FontManager.MakeDocumentSpecific();
            return fontManager.ToTextShaper(style).Shape(text);
        }

        [TestCase(0f)]
        [TestCase(0.3f)]
        public void MeasuredWidthMatchesGlyphPositions(float letterSpacing)
        {
            var result = Shape("Hello", letterSpacing);

            var first = result[0];
            var last = result[result.Length - 1];
            var drawnWidth = last.Position.X + last.Width - first.Position.X;

            result.MeasureWidth(0, result.Length - 1).Width.Should().BeApproximately(drawnWidth, 0.01f);
        }

        [Test]
        public void LetterSpacingIncreasesMeasuredWidth()
        {
            var normal = Shape("Hello", 0).MeasureWidth(0, 4).Width;
            var spaced = Shape("Hello", 0.3f).MeasureWidth(0, 4).Width;

            // four gaps between five letters, 0.3 em each at the default size
            var size = TextStyle.Default.ApplyGlobalStyle().Size!.Value;
            (spaced - normal).Should().BeApproximately(4 * 0.3f * size, 0.01f);
        }

        [Test]
        public void EnumeratorReturnsEveryGlyph()
        {
            var result = Shape("Hello", 0);

            result.Count().Should().Be(result.Length);
        }
    }
}
