using System.Collections.Generic;
using System.Linq;
using FossPDF.Drawing;
using FossPDF.Fluent;
using FossPDF.Helpers;
using FossPDF.Infrastructure;
using NUnit.Framework;

namespace FossPDF.UnitTests
{
    [NonParallelizable]
    public class FontSubsettingTests
    {
        private const string Digits = "0123456789";

        [TearDown]
        public void RemoveSubsetCallback()
        {
            FontManager.RegisterSubsetCallback(null!);
        }

        [Test]
        public void PageNumber_RequestsTheDigitsOfEveryPage()
        {
            var callbackInvoked = false;
            var missingDigits = new List<char>();

            FontManager.RegisterSubsetCallback((_, fonts) =>
            {
                callbackInvoked = true;

                foreach (var font in fonts)
                {
                    foreach (var digit in Digits)
                    {
                        if (font.ShaperFont.TryGetGlyph(digit, out var glyph) && !font.Glyphs.Contains(glyph))
                            missingDigits.Add(digit);
                    }
                }
            });

            // no digit appears in the content, so every digit has to come from the page numbers
            Document
                .Create(document =>
                {
                    document.Page(page =>
                    {
                        page.Size(PageSizes.A7);

                        page.Content().Column(column =>
                        {
                            foreach (var _ in Enumerable.Range(0, 12))
                            {
                                column.Item().Text("lorem ipsum");
                                column.Item().PageBreak();
                            }
                        });

                        page.Footer().Text(text => text.CurrentPageNumber());
                    });
                })
                .GeneratePdf();

            Assert.That(callbackInvoked, Is.True);
            Assert.That(missingDigits, Is.Empty);
        }

        [Test]
        public void TotalPages_RequestsDigitsThatNoPageNumberHasShownYet()
        {
            var missingDigits = new List<char>();

            FontManager.RegisterSubsetCallback((_, fonts) =>
            {
                foreach (var font in fonts)
                {
                    foreach (var digit in Digits)
                    {
                        if (font.ShaperFont.TryGetGlyph(digit, out var glyph) && !font.Glyphs.Contains(glyph))
                            missingDigits.Add(digit);
                    }
                }
            });

            // the total (7) is only known after the first pass, which shapes a placeholder instead
            Document
                .Create(document =>
                {
                    document.Page(page =>
                    {
                        page.Size(PageSizes.A7);

                        page.Content().Column(column =>
                        {
                            foreach (var _ in Enumerable.Range(0, 6))
                            {
                                column.Item().Text("lorem ipsum");
                                column.Item().PageBreak();
                            }
                        });

                        page.Footer().Text(text => text.TotalPages());
                    });
                })
                .GeneratePdf();

            Assert.That(missingDigits, Is.Empty);
        }
    }
}
