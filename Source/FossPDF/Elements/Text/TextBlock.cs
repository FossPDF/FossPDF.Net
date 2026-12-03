using System;
using System.Collections.Generic;
using System.Linq;
using FossPDF.Drawing;
using FossPDF.Elements.Text.Calculation;
using FossPDF.Elements.Text.Items;
using FossPDF.Infrastructure;
using HarfBuzzSharp;

namespace FossPDF.Elements.Text
{
    internal class TextBlock : Element, IStateResettable, IContentDirectionAware
    {
        public ContentDirection ContentDirection { get; set; }

        public HorizontalAlignment? Alignment { get; set; }
        public List<ITextBlockItem> Items { get; set; } = new List<ITextBlockItem>();

        public string Text => string.Join(" ", Items.OfType<TextBlockSpan>().Select(x => x.Text));

        private Queue<ITextBlockItem> RenderingQueue { get; set; }
        private int CurrentElementIndex { get; set; }

        private bool FontFallbackApplied { get; set; } = false;

        // The lines of the last layout request. Measure and Draw ask for the same lines several times per page;
        // items with content that depends on the page (page numbers, embedded elements) are never cached.
        private bool CanCacheLines { get; set; }
        private List<TextLine>? CachedLines { get; set; }
        private float CachedWidth { get; set; }
        private float CachedHeight { get; set; }
        private int CachedElementIndex { get; set; }
        private int CachedQueueCount { get; set; }

        private List<TextLine> GetLines(float availableWidth, float availableHeight)
        {
            if (CachedLines != null &&
                CachedWidth == availableWidth &&
                CachedHeight == availableHeight &&
                CachedElementIndex == CurrentElementIndex &&
                CachedQueueCount == RenderingQueue.Count)
            {
                return CachedLines;
            }

            var lines = DivideTextItemsIntoLines(availableWidth, availableHeight);

            if (CanCacheLines)
            {
                CachedLines = lines;
                CachedWidth = availableWidth;
                CachedHeight = availableHeight;
                CachedElementIndex = CurrentElementIndex;
                CachedQueueCount = RenderingQueue.Count;
            }

            return lines;
        }

        public void ResetState()
        {
            ApplyFontFallback();
            InitializeQueue();
            CurrentElementIndex = 0;
            CachedLines = null;

            CanCacheLines = true;
            foreach (var item in Items)
            {
                if (item is TextBlockPageNumber || item is not TextBlockSpan)
                    CanCacheLines = false;
            }

            void InitializeQueue()
            {
                // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                if (RenderingQueue == null)
                {
                    RenderingQueue = new Queue<ITextBlockItem>(Items);
                    return;
                }

                RenderingQueue.Clear();

                foreach (var item in Items)
                    RenderingQueue.Enqueue(item);
            }

            void ApplyFontFallback()
            {
                if (FontFallbackApplied)
                    return;

                Items = Items.ApplyFontFallback(PageContext).ToList();
                FontFallbackApplied = true;
            }
        }

        void SetDefaultAlignment()
        {
            if (Alignment.HasValue)
                return;

            Alignment = ContentDirection == ContentDirection.LeftToRight
                ? HorizontalAlignment.Left
                : HorizontalAlignment.Right;
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            SetDefaultAlignment();

            if (RenderingQueue.Count == 0)
                return SpacePlan.FullRender(Size.Zero);

            var lines = GetLines(availableSpace.Width, availableSpace.Height);

            if (lines.Count == 0)
                return SpacePlan.Wrap();

            var width = 0f;
            var height = 0f;
            var fullyRenderedItemsCount = 0;

            foreach (var line in lines)
            {
                width = Math.Max(width, line.Width);
                height += line.LineHeight;
                fullyRenderedItemsCount += CountFinishedItems(line);
            }

            if (width > availableSpace.Width + Size.Epsilon || height > availableSpace.Height + Size.Epsilon)
                return SpacePlan.Wrap();

            if (fullyRenderedItemsCount == RenderingQueue.Count)
                return SpacePlan.FullRender(width, height);

            return SpacePlan.PartialRender(width, height);
        }

        // An item ends in exactly one line element, the one with the last measurement.
        private static int CountFinishedItems(TextLine line)
        {
            var count = 0;

            foreach (var element in line.Elements)
            {
                if (element.Measurement.IsLast)
                    count++;
            }

            return count;
        }

        internal override void Draw(Size availableSpace)
        {
            SetDefaultAlignment();

            var lines = GetLines(availableSpace.Width, availableSpace.Height);
            CachedLines = null;

            if (lines.Count == 0)
                return;

            var topOffset = 0f;
            foreach (var line in lines)
            {

                var leftOffset = 0f;
                foreach (var item in line.Elements)
                {
                    if (!(item.Measurement.Width > 0.0))
                        continue;

                    var itemOffset = GetItemAlignmentOffset(item.Measurement);
                    var textDrawingRequest = new TextDrawingRequest
                    {
                        Canvas = Canvas,
                        PageContext = PageContext,

                        StartIndex = item.Measurement.StartIndex,
                        EndIndex = item.Measurement.EndIndex,

                        TextSize = new Size(item.Measurement.Width, line.LineHeight),
                        TotalAscent = line.Ascent
                    };

                    var canvasOffset = ContentDirection == ContentDirection.LeftToRight
                        ? new Position(leftOffset + itemOffset, topOffset - line.Ascent)
                        : new Position(availableSpace.Width - leftOffset - item.Measurement.Width + itemOffset, topOffset - line.Ascent);

                    Canvas.Translate(canvasOffset);
                    item.Item.Draw(textDrawingRequest);
                    Canvas.Translate(canvasOffset.Reverse());

                    leftOffset += item.Measurement.Width;
                }

                topOffset += line.LineHeight;
            }

            var finishedItems = 0;
            foreach (var line in lines)
                finishedItems += CountFinishedItems(line);

            for (var i = 0; i < finishedItems; i++)
                RenderingQueue.Dequeue();

            var lastLineElements = lines[lines.Count - 1].Elements;
            var lastElementMeasurement = lastLineElements[lastLineElements.Count - 1].Measurement;
            CurrentElementIndex = lastElementMeasurement.IsLast ? 0 : lastElementMeasurement.NextIndex;

            if (RenderingQueue.Count == 0)
                ResetState();

            float GetItemAlignmentOffset(TextMeasurementResult measurement)
            {
                var visualWidth = measurement.Width
                                  - measurement.FirstGlyphBearing
                                  + measurement.LastGlyphBearing;

                var emptySpace = availableSpace.Width - visualWidth;

                return Alignment switch
                {
                    HorizontalAlignment.Left => ContentDirection == ContentDirection.LeftToRight
                        ? -measurement.FirstGlyphBearing
                        : emptySpace + measurement.FirstGlyphBearing,

                    HorizontalAlignment.Right => ContentDirection == ContentDirection.LeftToRight
                        ? emptySpace - measurement.FirstGlyphBearing
                        : -measurement.FirstGlyphBearing,

                    HorizontalAlignment.Center => (emptySpace / 2) - measurement.FirstGlyphBearing,

                    _ => 0
                };
            }
        }

        public List<TextLine> DivideTextItemsIntoLines(float availableWidth, float availableHeight)
        {
            // the rendering queue holds the tail of Items, in order: walk it by index instead of copying it
            var nextItem = Items.Count - RenderingQueue.Count;
            var firstItem = Items.Count > 0 ? Items[0] : null;
            var currentItemIndex = CurrentElementIndex;
            var currentHeight = 0f;
            var lines = new List<TextLine>();

            while (nextItem < Items.Count)
            {
                var line = GetNextLine();

                if (line.Elements.Count == 0)
                    break;

                if (currentHeight + line.LineHeight > availableHeight + Size.Epsilon)
                    break;

                currentHeight += line.LineHeight;
                lines.Add(line);
            }

            return lines;

            TextLine GetNextLine()
            {
                var currentWidth = 0f;

                var currentLineElements = new List<TextLineElement>();

                while (true)
                {
                    if (nextItem >= Items.Count)
                        break;

                    var currentElement = Items[nextItem];

                    var measurementRequest = new TextMeasurementRequest
                    {
                        Canvas = Canvas,
                        PageContext = PageContext,

                        StartIndex = currentItemIndex,
                        AvailableWidth = availableWidth - currentWidth,

                        IsFirstElementInBlock = currentElement == firstItem,
                        IsFirstElementInLine = currentLineElements.Count == 0
                    };

                    var measurementResponse = currentElement.Measure(measurementRequest);

                    if (measurementResponse == null)
                        break;

                    currentLineElements.Add(new TextLineElement
                    {
                        Item = currentElement,
                        Measurement = measurementResponse
                    });

                    currentWidth += measurementResponse.Width;
                    currentItemIndex = measurementResponse.NextIndex;

                    if (!measurementResponse.IsLast)
                        break;

                    currentItemIndex = 0;
                    nextItem++;
                }

                return TextLine.From(currentLineElements);
            }
        }
    }
}
