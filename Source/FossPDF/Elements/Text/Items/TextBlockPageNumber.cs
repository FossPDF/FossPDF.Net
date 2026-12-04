using System;
using System.Collections.Generic;
using System.Linq;
using FossPDF.Elements.Text.Calculation;
using FossPDF.Infrastructure;

namespace FossPDF.Elements.Text.Items
{
    internal class TextBlockPageNumber : TextBlockSpan
    {
        public const string PageNumberPlaceholder = "123";
        public Func<IPageContext, string> Source { get; set; } = _ => PageNumberPlaceholder;
        protected override bool EnableTextCache => false;

        // The text changes from page to page, so the shaping result only ever holds the glyphs of
        // the page handled last. Font subsetting needs the glyphs of every page.
        private HashSet<uint> ShapedGlyphs { get; } = new();

        public override TextMeasurementResult? Measure(TextMeasurementRequest request)
        {
            UpdatePageNumberText(request.PageContext);
            var result = MeasureWithoutCache(request);
            RememberShapedGlyphs();
            return result;
        }

        public override void Draw(TextDrawingRequest request)
        {
            UpdatePageNumberText(request.PageContext);
            base.Draw(request);
            RememberShapedGlyphs();
        }

        public override List<uint>? GetGlyphCodepoints()
        {
            RememberShapedGlyphs();
            return ShapedGlyphs.ToList();
        }

        public override void ClearTextShapingResult()
        {
            // glyph ids change when the font is replaced by its subset
            ShapedGlyphs.Clear();
            base.ClearTextShapingResult();
        }

        private void RememberShapedGlyphs()
        {
            var glyphs = base.GetGlyphCodepoints();

            if (glyphs != null)
                ShapedGlyphs.UnionWith(glyphs);
        }

        private void UpdatePageNumberText(IPageContext context)
        {
            Text = Source(context) ?? string.Empty;
        }
    }
}
