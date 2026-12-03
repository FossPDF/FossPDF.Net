using System;
using System.Collections.Generic;
using System.Linq;
using FossPDF.Elements.Text.Items;

namespace FossPDF.Elements.Text.Calculation
{
    internal class TextLine
    {
        public List<TextLineElement> Elements { get; private set; }

        public float TextHeight { get; private set; }
        public float LineHeight { get; private set; }

        public float Ascent { get; private set; }
        public float Descent { get; private set; }

        public float Width { get; private set; }

        public static TextLine From(List<TextLineElement> elements)
        {
            if (elements.Count == 0)
            {
                return new TextLine
                {
                    Elements = elements
                };
            }

            var textHeight = float.MinValue;
            var lineHeight = float.MinValue;
            var ascent = float.MaxValue;
            var descent = float.MinValue;
            var width = 0f;

            foreach (var element in elements)
            {
                var measurement = element.Measurement;
                textHeight = Math.Max(textHeight, measurement.Height);
                lineHeight = Math.Max(lineHeight, measurement.LineHeight * measurement.Height);
                ascent = Math.Min(ascent, measurement.Ascent);
                descent = Math.Max(descent, measurement.Descent);
                width += measurement.Width;
            }

            return new TextLine
            {
                Elements = elements,

                TextHeight = textHeight,
                LineHeight = lineHeight,

                Ascent = ascent - (lineHeight - textHeight) / 2,
                Descent = descent + (lineHeight - textHeight) / 2,

                Width = width
            };
        }
    }
}
