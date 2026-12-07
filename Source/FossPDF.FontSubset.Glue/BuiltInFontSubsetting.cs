using FossPDF.Drawing;

namespace FossPDF.FontSubset.Glue;

public static class BuiltInFontSubsetting
{
    public static Action<DocumentSpecificFontManager, IEnumerable<FontToBeSubset>> Callback =>
        (fontManager, subsets) =>
        {
            // each task returns its own result, so no collection is shared between threads
            var tasks = subsets
                .Select(fontToBeSubset => Task.Run(() => new FontSubsetBuilder()
                    .SetFont(fontToBeSubset.ShaperFont)
                    .AddGlyphs(fontToBeSubset.Glyphs)
                    .Build()))
                .ToArray();

            var newFonts = Task.WhenAll(tasks).GetAwaiter().GetResult();

            fontManager.ClearCacheReadyForSubsets();

            foreach (var newFont in newFonts)
            {
                using var stream = new MemoryStream(newFont);
                fontManager.RegisterFont(stream);
            }
        };
}
