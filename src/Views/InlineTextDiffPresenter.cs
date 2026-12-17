using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.Utilities;

namespace SourceGit.Views
{
    /// <summary>
    ///     Draws a unified text diff at its full height, without a scroll viewer of its own, so that it can be
    ///     placed in the flow of an outer scroll viewer. Only the lines in the effective viewport are drawn.
    ///     A diff is shown by two instances: the gutter (line numbers and +/- markers) and the contents, so that
    ///     the contents can scroll horizontally while the line numbers stay in place.
    /// </summary>
    public class InlineTextDiffPresenter : Control
    {
        public static readonly StyledProperty<Models.TextDiff> DiffProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, Models.TextDiff>(nameof(Diff));

        public Models.TextDiff Diff
        {
            get => GetValue(DiffProperty);
            set => SetValue(DiffProperty, value);
        }

        public static readonly StyledProperty<bool> IsGutterProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, bool>(nameof(IsGutter));

        public bool IsGutter
        {
            get => GetValue(IsGutterProperty);
            set => SetValue(IsGutterProperty, value);
        }

        public static readonly StyledProperty<FontFamily> FontFamilyProperty =
            TextElement.FontFamilyProperty.AddOwner<InlineTextDiffPresenter>();

        public FontFamily FontFamily
        {
            get => GetValue(FontFamilyProperty);
            set => SetValue(FontFamilyProperty, value);
        }

        public static readonly StyledProperty<double> FontSizeProperty =
            TextElement.FontSizeProperty.AddOwner<InlineTextDiffPresenter>();

        public double FontSize
        {
            get => GetValue(FontSizeProperty);
            set => SetValue(FontSizeProperty, value);
        }

        public static readonly StyledProperty<IBrush> ForegroundProperty =
            TextElement.ForegroundProperty.AddOwner<InlineTextDiffPresenter>();

        public IBrush Foreground
        {
            get => GetValue(ForegroundProperty);
            set => SetValue(ForegroundProperty, value);
        }

        public static readonly StyledProperty<IBrush> SecondaryForegroundProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, IBrush>(nameof(SecondaryForeground), Brushes.Gray);

        /// <summary>
        ///     Brush of the line numbers, the hunk headers and the hidden symbols.
        /// </summary>
        public IBrush SecondaryForeground
        {
            get => GetValue(SecondaryForegroundProperty);
            set => SetValue(SecondaryForegroundProperty, value);
        }

        public static readonly StyledProperty<IBrush> LineBrushProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, IBrush>(nameof(LineBrush), new SolidColorBrush(Colors.DarkGray));

        public IBrush LineBrush
        {
            get => GetValue(LineBrushProperty);
            set => SetValue(LineBrushProperty, value);
        }

        public static readonly StyledProperty<IBrush> IndicatorBackgroundProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, IBrush>(nameof(IndicatorBackground), new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)));

        public IBrush IndicatorBackground
        {
            get => GetValue(IndicatorBackgroundProperty);
            set => SetValue(IndicatorBackgroundProperty, value);
        }

        public static readonly StyledProperty<IBrush> AddedContentBackgroundProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, IBrush>(nameof(AddedContentBackground), new SolidColorBrush(Color.FromArgb(60, 0, 255, 0)));

        public IBrush AddedContentBackground
        {
            get => GetValue(AddedContentBackgroundProperty);
            set => SetValue(AddedContentBackgroundProperty, value);
        }

        public static readonly StyledProperty<IBrush> DeletedContentBackgroundProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, IBrush>(nameof(DeletedContentBackground), new SolidColorBrush(Color.FromArgb(60, 255, 0, 0)));

        public IBrush DeletedContentBackground
        {
            get => GetValue(DeletedContentBackgroundProperty);
            set => SetValue(DeletedContentBackgroundProperty, value);
        }

        public static readonly StyledProperty<IBrush> AddedHighlightBrushProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, IBrush>(nameof(AddedHighlightBrush), new SolidColorBrush(Color.FromArgb(90, 0, 255, 0)));

        public IBrush AddedHighlightBrush
        {
            get => GetValue(AddedHighlightBrushProperty);
            set => SetValue(AddedHighlightBrushProperty, value);
        }

        public static readonly StyledProperty<IBrush> DeletedHighlightBrushProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, IBrush>(nameof(DeletedHighlightBrush), new SolidColorBrush(Color.FromArgb(80, 255, 0, 0)));

        public IBrush DeletedHighlightBrush
        {
            get => GetValue(DeletedHighlightBrushProperty);
            set => SetValue(DeletedHighlightBrushProperty, value);
        }

        public static readonly StyledProperty<bool> ShowHiddenSymbolsProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, bool>(nameof(ShowHiddenSymbols));

        public bool ShowHiddenSymbols
        {
            get => GetValue(ShowHiddenSymbolsProperty);
            set => SetValue(ShowHiddenSymbolsProperty, value);
        }

        public static readonly StyledProperty<int> TabWidthProperty =
            AvaloniaProperty.Register<InlineTextDiffPresenter, int>(nameof(TabWidth), 4);

        public int TabWidth
        {
            get => GetValue(TabWidthProperty);
            set => SetValue(TabWidthProperty, value);
        }

        static InlineTextDiffPresenter()
        {
            AffectsMeasure<InlineTextDiffPresenter>(
                DiffProperty,
                IsGutterProperty,
                FontFamilyProperty,
                FontSizeProperty,
                ShowHiddenSymbolsProperty,
                TabWidthProperty);

            AffectsRender<InlineTextDiffPresenter>(
                ForegroundProperty,
                SecondaryForegroundProperty,
                LineBrushProperty,
                IndicatorBackgroundProperty,
                AddedContentBackgroundProperty,
                DeletedContentBackgroundProperty,
                AddedHighlightBrushProperty,
                DeletedHighlightBrushProperty);
        }

        public InlineTextDiffPresenter()
        {
            EffectiveViewportChanged += OnEffectiveViewportChanged;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == DiffProperty ||
                change.Property == FontFamilyProperty ||
                change.Property == FontSizeProperty ||
                change.Property == ShowHiddenSymbolsProperty ||
                change.Property == TabWidthProperty)
            {
                _metrics = null;
                ClearLayouts();
            }
            else if (change.Property == ForegroundProperty ||
                change.Property == SecondaryForegroundProperty)
            {
                ClearLayouts();
            }
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            ClearLayouts();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var lines = Diff?.Lines;
            if (lines == null || lines.Count == 0)
                return new Size(0, 0);

            var metrics = GetMetrics();
            var height = PADDING_Y * 2 + lines.Count * metrics.LineHeight;
            var width = IsGutter ? metrics.GutterWidth : CONTENT_PADDING_LEFT + metrics.ContentWidth + CONTENT_PADDING_RIGHT;
            return new Size(width, height);
        }

        public override void Render(DrawingContext context)
        {
            var lines = Diff?.Lines;
            if (lines == null || lines.Count == 0)
                return;

            var metrics = GetMetrics();
            var (first, last) = GetLinesInViewport(OVERSCAN_LINES);
            _renderedFirst = first;
            _renderedLast = last;

            var width = Bounds.Width;
            for (var i = first; i <= last; i++)
            {
                var line = lines[i];
                var y = PADDING_Y + i * metrics.LineHeight;

                var bg = line.Type switch
                {
                    Models.TextDiffLineType.Added => AddedContentBackground,
                    Models.TextDiffLineType.Deleted => DeletedContentBackground,
                    Models.TextDiffLineType.Indicator => IndicatorBackground,
                    _ => null,
                };

                if (bg != null)
                    context.DrawRectangle(bg, null, new Rect(0, y, width, metrics.LineHeight));

                if (IsGutter)
                    RenderGutterLine(context, metrics, line, y);
                else
                    RenderContentLine(context, metrics, i, line, y);
            }

            if (IsGutter)
            {
                var x = Math.Floor(width) - 0.5;
                context.DrawLine(new Pen(LineBrush), new Point(x, 0), new Point(x, Bounds.Height));
            }
        }

        private void RenderGutterLine(DrawingContext context, Metrics metrics, Models.TextDiffLine line, double y)
        {
            if (line.Type == Models.TextDiffLineType.Indicator)
                return;

            var oldNumberRight = GUTTER_PADDING_LEFT + metrics.NumberWidth;
            var newNumberRight = oldNumberRight + GUTTER_NUMBER_SPACING + metrics.NumberWidth;

            if (line.OldLineNumber > 0)
                DrawTextAlignedRight(context, metrics, line.OldLine, SecondaryForeground, oldNumberRight, y);

            if (line.NewLineNumber > 0)
                DrawTextAlignedRight(context, metrics, line.NewLine, SecondaryForeground, newNumberRight, y);

            var marker = line.Type switch
            {
                Models.TextDiffLineType.Added => "+",
                Models.TextDiffLineType.Deleted => "-",
                _ => null,
            };

            if (marker != null)
            {
                var brush = line.Type == Models.TextDiffLineType.Added ? Brushes.Green : Brushes.Red;
                DrawTextAlignedRight(context, metrics, marker, brush, newNumberRight + GUTTER_MARKER_SPACING + metrics.CharWidth, y);
            }
        }

        private void DrawTextAlignedRight(DrawingContext context, Metrics metrics, string text, IBrush brush, double right, double y)
        {
            var formatted = new FormattedText(
                text,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                metrics.Typeface,
                FontSize,
                brush);

            context.DrawText(formatted, new Point(right - formatted.WidthIncludingTrailingWhitespace, y + (metrics.LineHeight - formatted.Height) * 0.5));
        }

        private void RenderContentLine(DrawingContext context, Metrics metrics, int index, Models.TextDiffLine line, double y)
        {
            var layout = GetLineLayout(metrics, index, line);
            var x = CONTENT_PADDING_LEFT;
            var textY = y + (metrics.LineHeight - layout.Layout.Height) * 0.5;

            if (line.Highlights.Count > 0 &&
                (line.Type == Models.TextDiffLineType.Added || line.Type == Models.TextDiffLineType.Deleted))
            {
                var highlightBrush = line.Type == Models.TextDiffLineType.Added ? AddedHighlightBrush : DeletedHighlightBrush;
                var map = layout.Map;
                var maxIdx = map.Length - 1;

                foreach (var highlight in line.Highlights)
                {
                    var start = Math.Clamp(highlight.Start, 0, maxIdx);
                    var end = Math.Clamp(highlight.End + 1, 0, maxIdx);
                    if (end <= start)
                        continue;

                    var displayStart = map[start];
                    var displayLength = map[end] - displayStart;
                    if (displayLength <= 0)
                        continue;

                    foreach (var rect in layout.Layout.HitTestTextRange(displayStart, displayLength))
                        context.DrawRectangle(highlightBrush, null, new Rect(x + rect.X, y, rect.Width, metrics.LineHeight));
                }
            }

            layout.Layout.Draw(context, new Point(x, textY));

            var lineWidth = layout.Layout.WidthIncludingTrailingWhitespace;
            if (lineWidth > metrics.ContentWidth)
            {
                // The width of the contents is estimated from the number of characters. Grow it when a line drawn is wider.
                metrics.ContentWidth = lineWidth;
                Dispatcher.UIThread.Post(InvalidateMeasure);
            }
        }

        private LineLayout GetLineLayout(Metrics metrics, int index, Models.TextDiffLine line)
        {
            if (_layouts.TryGetValue(index, out var cached))
                return cached;

            if (_layouts.Count >= MAX_CACHED_LAYOUTS)
                ClearLayouts();

            var content = line.Content ?? string.Empty;
            var isIndicator = line.Type == Models.TextDiffLineType.Indicator;
            var showHiddenSymbols = ShowHiddenSymbols && !isIndicator;
            var tabWidth = Math.Max(1, TabWidth);
            var visibleLength = Math.Min(content.Length, MAX_LINE_LENGTH);

            var builder = new StringBuilder(visibleLength + 16);
            var map = new int[visibleLength + 1];
            var symbols = showHiddenSymbols ? new List<(int, int)>() : null;

            for (var i = 0; i < visibleLength; i++)
            {
                map[i] = builder.Length;

                var ch = content[i];
                switch (ch)
                {
                    case '\t':
                        var spaces = tabWidth - (builder.Length % tabWidth);
                        if (showHiddenSymbols)
                        {
                            AddSymbolSpan(symbols, builder.Length, 1);
                            builder.Append('→');
                            builder.Append(' ', spaces - 1);
                        }
                        else
                        {
                            builder.Append(' ', spaces);
                        }
                        break;
                    case ' ':
                        if (showHiddenSymbols)
                        {
                            AddSymbolSpan(symbols, builder.Length, 1);
                            builder.Append('·');
                        }
                        else
                        {
                            builder.Append(' ');
                        }
                        break;
                    case '\r':
                    case '\n':
                        break;
                    default:
                        builder.Append(ch);
                        break;
                }
            }

            map[visibleLength] = builder.Length;

            if (content.Length > visibleLength)
            {
                var trimmedStart = builder.Length;
                builder.Append($"...({content.Length - visibleLength} characters trimmed)");
                symbols ??= [];
                AddSymbolSpan(symbols, trimmedStart, builder.Length - trimmedStart);
            }

            var typeface = isIndicator ? metrics.ItalicTypeface : metrics.Typeface;
            var foreground = isIndicator ? SecondaryForeground : Foreground;

            List<ValueSpan<TextRunProperties>> overrides = null;
            if (symbols is { Count: > 0 })
            {
                var symbolProps = new GenericTextRunProperties(typeface, FontSize, foregroundBrush: SecondaryForeground);
                overrides = new List<ValueSpan<TextRunProperties>>(symbols.Count);
                foreach (var (start, length) in symbols)
                    overrides.Add(new ValueSpan<TextRunProperties>(start, length, symbolProps));
            }

            var layout = new TextLayout(
                builder.ToString(),
                typeface,
                FontSize,
                foreground,
                textStyleOverrides: overrides);

            var result = new LineLayout(layout, map);
            _layouts[index] = result;
            return result;
        }

        private void ClearLayouts()
        {
            // The layouts are not disposed: the glyph runs of the last frame drawn may still be in use by the renderer.
            _layouts.Clear();
        }

        private static void AddSymbolSpan(List<(int, int)> spans, int start, int length)
        {
            if (spans.Count > 0)
            {
                var (lastStart, lastLength) = spans[^1];
                if (lastStart + lastLength == start)
                {
                    spans[^1] = (lastStart, lastLength + length);
                    return;
                }
            }

            spans.Add((start, length));
        }

        private (int, int) GetLinesInViewport(int overscan)
        {
            var count = Diff?.Lines?.Count ?? 0;
            if (count == 0)
                return (0, -1);

            if (!_hasViewport)
                return (0, Math.Min(count - 1, 2 * OVERSCAN_LINES));

            if (_viewport.Width <= 0 || _viewport.Height <= 0)
                return (0, -1);

            var lineHeight = GetMetrics().LineHeight;
            var first = (int)Math.Floor((_viewport.Top - PADDING_Y) / lineHeight) - overscan;
            var last = (int)Math.Ceiling((_viewport.Bottom - PADDING_Y) / lineHeight) + overscan;
            first = Math.Max(0, first);
            last = Math.Min(count - 1, last);
            return first > last ? (0, -1) : (first, last);
        }

        private void OnEffectiveViewportChanged(object sender, EffectiveViewportChangedEventArgs e)
        {
            _viewport = e.EffectiveViewport;
            _hasViewport = true;

            var (first, last) = GetLinesInViewport(0);
            if (first > last)
                return;

            if (first < _renderedFirst || last > _renderedLast)
                InvalidateVisual();
        }

        private Metrics GetMetrics()
        {
            if (_metrics != null)
                return _metrics;

            var fontFamily = FontFamily ?? FontFamily.Default;
            var typeface = new Typeface(fontFamily);
            var italic = new Typeface(fontFamily, FontStyle.Italic);
            var sample = new TextLayout("0", typeface, FontSize, Foreground);

            var metrics = new Metrics();
            metrics.Typeface = typeface;
            metrics.ItalicTypeface = italic;
            metrics.LineHeight = Math.Ceiling(sample.Height) + 2;
            metrics.CharWidth = sample.WidthIncludingTrailingWhitespace;

            var maxLineNumber = 0;
            var maxColumns = 0;
            var tabWidth = Math.Max(1, TabWidth);
            var lines = Diff?.Lines;
            if (lines != null)
            {
                foreach (var line in lines)
                {
                    maxLineNumber = Math.Max(maxLineNumber, Math.Max(line.OldLineNumber, line.NewLineNumber));
                    maxColumns = Math.Max(maxColumns, CountColumns(line.Content, tabWidth));
                }
            }

            var digits = Math.Max(2, maxLineNumber.ToString(CultureInfo.InvariantCulture).Length);
            metrics.NumberWidth = digits * metrics.CharWidth;
            metrics.GutterWidth = GUTTER_PADDING_LEFT + metrics.NumberWidth * 2 + GUTTER_NUMBER_SPACING + GUTTER_MARKER_SPACING + metrics.CharWidth + GUTTER_PADDING_RIGHT;
            metrics.ContentWidth = maxColumns * metrics.CharWidth;

            _metrics = metrics;
            return metrics;
        }

        private static int CountColumns(string content, int tabWidth)
        {
            if (string.IsNullOrEmpty(content))
                return 0;

            var length = Math.Min(content.Length, MAX_LINE_LENGTH);
            var columns = 0;
            for (var i = 0; i < length; i++)
            {
                if (content[i] == '\t')
                    columns += tabWidth - (columns % tabWidth);
                else
                    columns++;
            }

            if (content.Length > length)
                columns += 32;

            return columns;
        }

        private class Metrics
        {
            public Typeface Typeface { get; set; }
            public Typeface ItalicTypeface { get; set; }
            public double LineHeight { get; set; }
            public double CharWidth { get; set; }
            public double NumberWidth { get; set; }
            public double GutterWidth { get; set; }
            public double ContentWidth { get; set; }
        }

        private record LineLayout(TextLayout Layout, int[] Map);

        private const double PADDING_Y = 4;
        private const double GUTTER_PADDING_LEFT = 8;
        private const double GUTTER_NUMBER_SPACING = 8;
        private const double GUTTER_MARKER_SPACING = 8;
        private const double GUTTER_PADDING_RIGHT = 6;
        private const double CONTENT_PADDING_LEFT = 8;
        private const double CONTENT_PADDING_RIGHT = 16;
        private const int OVERSCAN_LINES = 40;
        private const int MAX_LINE_LENGTH = 1000;
        private const int MAX_CACHED_LAYOUTS = 2000;

        private Metrics _metrics = null;
        private readonly Dictionary<int, LineLayout> _layouts = new();
        private Rect _viewport;
        private bool _hasViewport = false;
        private int _renderedFirst = 0;
        private int _renderedLast = -1;
    }
}
