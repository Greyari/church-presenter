using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FlowDirection = System.Windows.FlowDirection;
using FontFamily = System.Windows.Media.FontFamily;
using FontStyle = System.Windows.FontStyle;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace ChurchStage.Controls;

/// <summary>
/// Kontrol teks kustom WPF yang merender teks tajam dengan garis tepi (outline),
/// bayangan opsional, pemotongan kata (word wrap), perataan vertikal/horizontal,
/// penyesuaian ukuran font otomatis (auto-fit) menggunakan pencarian biner,
/// jarak antar huruf (letter spacing), serta mode penekanan kata kunci ibadah (WordEmphasisMode).
/// </summary>
public class OutlinedTextBlock : FrameworkElement
{
    private static readonly Brush ShadowFillBrush;
    private static readonly Brush ShadowStrokeBrush;
    private static readonly Brush GlowShadowBrush;

    private static readonly HashSet<string> WorshipKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "TUHAN", "YESUS", "ALLAH", "KASIH", "BAIK", "RENCANA", "HARAPAN",
        "IMAN", "MULIA", "KUASA", "KEKAL", "TERANG", "DAMAI", "SURGA",
        "RAJA", "BAPA", "ROH", "HIDUP", "KARYA", "JANJI", "PERCAYA",
        "SEGALANYA", "KEBAIKAN"
    };

    private static readonly char[] PunctuationTrimChars =
        { ',', '.', '!', '?', ';', ':', '"', '\'', '(', ')', '[', ']', '—', '–', '-' };

    private Geometry? _cachedGeometry;
    private double _cachedFontSize;
    private Size _cachedRenderSize;

    static OutlinedTextBlock()
    {
        var shadowFill = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0));
        shadowFill.Freeze();
        ShadowFillBrush = shadowFill;

        var shadowStroke = new SolidColorBrush(Color.FromArgb(130, 0, 0, 0));
        shadowStroke.Freeze();
        ShadowStrokeBrush = shadowStroke;

        var glowShadow = new SolidColorBrush(Color.FromArgb(95, 0, 0, 0));
        glowShadow.Freeze();
        GlowShadowBrush = glowShadow;
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            string.Empty,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty FontFamilyProperty = DependencyProperty.Register(
        nameof(FontFamily),
        typeof(FontFamily),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            new FontFamily("Segoe UI"),
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty FontWeightProperty = DependencyProperty.Register(
        nameof(FontWeight),
        typeof(FontWeight),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            FontWeights.Bold,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty FontStyleProperty = DependencyProperty.Register(
        nameof(FontStyle),
        typeof(FontStyle),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            FontStyles.Normal,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty MaxFontSizeProperty = DependencyProperty.Register(
        nameof(MaxFontSize),
        typeof(double),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            72.0,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty MinFontSizeProperty = DependencyProperty.Register(
        nameof(MinFontSize),
        typeof(double),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            16.0,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty AutoFitProperty = DependencyProperty.Register(
        nameof(AutoFit),
        typeof(bool),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            true,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill),
        typeof(Brush),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            Brushes.White,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke),
        typeof(Brush),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            Brushes.Black,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness),
        typeof(double),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            3.0,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty TextAlignmentProperty = DependencyProperty.Register(
        nameof(TextAlignment),
        typeof(TextAlignment),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            TextAlignment.Center,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty DropShadowEnabledProperty = DependencyProperty.Register(
        nameof(DropShadowEnabled),
        typeof(bool),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            true,
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineHeightRatioProperty = DependencyProperty.Register(
        nameof(LineHeightRatio),
        typeof(double),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            1.25,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty LetterSpacingProperty = DependencyProperty.Register(
        nameof(LetterSpacing),
        typeof(double),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            0.0,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    public static readonly DependencyProperty WordEmphasisModeProperty = DependencyProperty.Register(
        nameof(WordEmphasisMode),
        typeof(bool),
        typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(
            false,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            OnTextPropertyChanged));

    /// <summary>
    /// Teks yang akan dirender pada kontrol.
    /// </summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>
    /// Keluarga font untuk teks.
    /// </summary>
    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    /// <summary>
    /// Ketebalan font (default: Bold).
    /// </summary>
    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    /// <summary>
    /// Gaya font (Normal, Italic, Oblique).
    /// </summary>
    public FontStyle FontStyle
    {
        get => (FontStyle)GetValue(FontStyleProperty);
        set => SetValue(FontStyleProperty, value);
    }

    /// <summary>
    /// Ukuran font maksimal (default: 72).
    /// </summary>
    public double MaxFontSize
    {
        get => (double)GetValue(MaxFontSizeProperty);
        set => SetValue(MaxFontSizeProperty, value);
    }

    /// <summary>
    /// Ukuran font minimal saat mode AutoFit aktif (default: 16).
    /// </summary>
    public double MinFontSize
    {
        get => (double)GetValue(MinFontSizeProperty);
        set => SetValue(MinFontSizeProperty, value);
    }

    /// <summary>
    /// Menentukan apakah ukuran font disesuaikan otomatis agar pas di dalam kontainer.
    /// </summary>
    public bool AutoFit
    {
        get => (bool)GetValue(AutoFitProperty);
        set => SetValue(AutoFitProperty, value);
    }

    /// <summary>
    /// Kuas warna isi teks (default: Putih).
    /// </summary>
    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>
    /// Kuas warna garis tepi/outline teks (default: Hitam).
    /// </summary>
    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    /// <summary>
    /// Ketebalan garis tepi/outline teks dalam satuan DIP (default: 3.0).
    /// </summary>
    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    /// <summary>
    /// Perataan horizontal teks (default: Center).
    /// </summary>
    public TextAlignment TextAlignment
    {
        get => (TextAlignment)GetValue(TextAlignmentProperty);
        set => SetValue(TextAlignmentProperty, value);
    }

    /// <summary>
    /// Menentukan apakah efek bayangan jatuh (drop shadow) dirender.
    /// </summary>
    public bool DropShadowEnabled
    {
        get => (bool)GetValue(DropShadowEnabledProperty);
        set => SetValue(DropShadowEnabledProperty, value);
    }

    /// <summary>
    /// Rasio tinggi baris terhadap ukuran font (default: 1.25).
    /// </summary>
    public double LineHeightRatio
    {
        get => (double)GetValue(LineHeightRatioProperty);
        set => SetValue(LineHeightRatioProperty, value);
    }

    /// <summary>
    /// Jarak tambahan antar huruf dalam satuan DIP untuk efek dynamic tracking (default: 0.0).
    /// </summary>
    public double LetterSpacing
    {
        get => (double)GetValue(LetterSpacingProperty);
        set => SetValue(LetterSpacingProperty, value);
    }

    /// <summary>
    /// Mengaktifkan mode penekanan kata kunci ibadah (kata kunci lebih besar, tebal, dan kapital).
    /// </summary>
    public bool WordEmphasisMode
    {
        get => (bool)GetValue(WordEmphasisModeProperty);
        set => SetValue(WordEmphasisModeProperty, value);
    }

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is OutlinedTextBlock control)
        {
            control.InvalidateGeometryCache();
        }
    }

    private void InvalidateGeometryCache()
    {
        _cachedGeometry = null;
        _cachedRenderSize = Size.Empty;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (string.IsNullOrEmpty(Text))
        {
            return new Size(0, 0);
        }

        var margin = GetSafePadding();
        var hasFiniteWidth = !double.IsInfinity(availableSize.Width) && !double.IsNaN(availableSize.Width);
        var hasFiniteHeight = !double.IsInfinity(availableSize.Height) && !double.IsNaN(availableSize.Height);

        var maxWidth = hasFiniteWidth ? Math.Max(1.0, availableSize.Width - margin * 2.0) : double.PositiveInfinity;
        var maxHeight = hasFiniteHeight ? Math.Max(1.0, availableSize.Height - margin * 2.0) : double.PositiveInfinity;

        var fontSize = ComputeBestFontSize(maxWidth, maxHeight);
        var measured = MeasureTextBounds(fontSize, maxWidth);

        var desiredWidth = Math.Ceiling(measured.Width + margin * 2.0);
        var desiredHeight = Math.Ceiling(measured.Height + margin * 2.0);

        if (hasFiniteWidth)
        {
            desiredWidth = Math.Min(availableSize.Width, desiredWidth);
        }

        if (hasFiniteHeight)
        {
            desiredHeight = Math.Min(availableSize.Height, desiredHeight);
        }

        return new Size(Math.Max(0, desiredWidth), Math.Max(0, desiredHeight));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_cachedRenderSize != finalSize)
        {
            InvalidateGeometryCache();
        }

        return base.ArrangeOverride(finalSize);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        if (string.IsNullOrEmpty(Text) || RenderSize.Width <= 0 || RenderSize.Height <= 0)
        {
            return;
        }

        EnsureGeometry(RenderSize);

        if (_cachedGeometry is null || _cachedGeometry.IsEmpty())
        {
            return;
        }

        var strokeThickness = Math.Max(0.0, StrokeThickness);

        // Gambar bayangan jatuh (dan glow lembut saat mode WordEmphasisMode) di belakang teks.
        if (DropShadowEnabled)
        {
            var shadowOffset = Math.Max(2.0, Math.Min(8.0, _cachedFontSize * 0.06 + strokeThickness * 0.5));

            if (WordEmphasisMode)
            {
                var glowPen = new Pen(GlowShadowBrush, Math.Max(4.0, strokeThickness * 3.4))
                {
                    LineJoin = PenLineJoin.Round,
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round
                };
                glowPen.Freeze();
                drawingContext.DrawGeometry(null, glowPen, _cachedGeometry);
            }

            drawingContext.PushTransform(new TranslateTransform(shadowOffset, shadowOffset));

            if (strokeThickness > 0)
            {
                var shadowPen = new Pen(ShadowStrokeBrush, strokeThickness * 2.0)
                {
                    LineJoin = PenLineJoin.Round,
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round
                };
                shadowPen.Freeze();
                drawingContext.DrawGeometry(null, shadowPen, _cachedGeometry);
            }

            drawingContext.DrawGeometry(ShadowFillBrush, null, _cachedGeometry);
            drawingContext.Pop();
        }

        // Gambar garis tepi (outline) di belakang isi teks agar bentuk huruf tetap tegas dan tidak terpotong.
        if (strokeThickness > 0 && Stroke is not null)
        {
            var strokePen = new Pen(Stroke, strokeThickness * 2.0)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            drawingContext.DrawGeometry(null, strokePen, _cachedGeometry);
        }

        // Gambar isi teks utama di lapisan paling atas.
        if (Fill is not null)
        {
            drawingContext.DrawGeometry(Fill, null, _cachedGeometry);
        }
    }

    private void EnsureGeometry(Size targetSize)
    {
        if (_cachedGeometry is not null && _cachedRenderSize == targetSize)
        {
            return;
        }

        var margin = GetSafePadding();
        var innerWidth = Math.Max(1.0, targetSize.Width - margin * 2.0);
        var innerHeight = Math.Max(1.0, targetSize.Height - margin * 2.0);

        _cachedFontSize = ComputeBestFontSize(innerWidth, innerHeight);
        var geometry = BuildTextGeometry(_cachedFontSize, innerWidth, innerHeight, margin);

        if (geometry.CanFreeze)
        {
            geometry.Freeze();
        }

        _cachedGeometry = geometry;
        _cachedRenderSize = targetSize;
    }

    private Geometry BuildTextGeometry(double fontSize, double innerWidth, double innerHeight, double margin)
    {
        if (WordEmphasisMode)
        {
            return BuildWordEmphasisGeometry(fontSize, innerWidth, innerHeight, margin);
        }

        if (LetterSpacing > 0.05)
        {
            return BuildLetterSpacedGeometry(fontSize, innerWidth, innerHeight, margin);
        }

        var formattedText = CreateFormattedText(Text ?? string.Empty, fontSize, innerWidth, FontWeight);
        var offsetY = margin + Math.Max(0.0, (innerHeight - formattedText.Height) / 2.0);
        return formattedText.BuildGeometry(new Point(margin, offsetY));
    }

    private double ComputeBestFontSize(double maxWidth, double maxHeight)
    {
        var maxSize = Math.Max(1.0, MaxFontSize);
        var minSize = Math.Clamp(MinFontSize, 1.0, maxSize);

        if (!AutoFit || double.IsInfinity(maxWidth) || double.IsInfinity(maxHeight))
        {
            return maxSize;
        }

        // Cek langsung ukuran maksimal terlebih dahulu.
        if (FitsWithinBounds(maxSize, maxWidth, maxHeight))
        {
            return maxSize;
        }

        // Jika ukuran minimal pun tidak muat, gunakan ukuran minimal agar tetap terbaca.
        if (!FitsWithinBounds(minSize, maxWidth, maxHeight))
        {
            return minSize;
        }

        // Pencarian biner untuk menemukan ukuran font terbesar yang muat tanpa terpotong.
        var low = minSize;
        var high = maxSize;
        var best = minSize;

        for (var i = 0; i < 14; i++)
        {
            var mid = (low + high) * 0.5;
            if (FitsWithinBounds(mid, maxWidth, maxHeight))
            {
                best = mid;
                low = mid;
            }
            else
            {
                high = mid;
            }

            if (high - low < 0.25)
            {
                break;
            }
        }

        return best;
    }

    private bool FitsWithinBounds(double fontSize, double maxWidth, double maxHeight)
    {
        var bounds = MeasureTextBounds(fontSize, maxWidth);
        return bounds.Height <= maxHeight + 0.5 && bounds.Width <= maxWidth + 0.5;
    }

    private Size MeasureTextBounds(double fontSize, double maxWidth)
    {
        if (WordEmphasisMode)
        {
            var lines = LayoutWordEmphasisLines(fontSize, maxWidth, out var totalHeight, out var maxLineWidth);
            _ = lines;
            return new Size(maxLineWidth, totalHeight);
        }

        if (LetterSpacing > 0.05)
        {
            var lines = LayoutLetterSpacedLines(fontSize, maxWidth, out var totalHeight, out var maxLineWidth);
            _ = lines;
            return new Size(maxLineWidth, totalHeight);
        }

        var formattedText = CreateFormattedText(Text ?? string.Empty, fontSize, maxWidth, FontWeight);
        return new Size(formattedText.WidthIncludingTrailingWhitespace, formattedText.Height);
    }

    private Geometry BuildLetterSpacedGeometry(double fontSize, double innerWidth, double innerHeight, double margin)
    {
        var lines = LayoutLetterSpacedLines(fontSize, innerWidth, out var totalHeight, out _);
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        var lineRatio = LineHeightRatio > 0.5 ? LineHeightRatio : 1.25;
        var lineStep = fontSize * lineRatio;
        var spacing = LetterSpacing;

        var currentY = margin + Math.Max(0.0, (innerHeight - totalHeight) / 2.0);

        foreach (var line in lines)
        {
            var startX = ComputeAlignedX(margin, innerWidth, line.Width);
            var x = startX;

            for (var i = 0; i < line.Text.Length; i++)
            {
                var ch = line.Text[i].ToString();
                var charFt = CreateSingleRunFormattedText(ch, fontSize, FontWeight);
                var charGeom = charFt.BuildGeometry(new Point(x, currentY));
                if (!charGeom.IsEmpty())
                {
                    group.Children.Add(charGeom);
                }

                x += charFt.WidthIncludingTrailingWhitespace + spacing;
            }

            currentY += lineStep;
        }

        return group;
    }

    private List<SpacedLine> LayoutLetterSpacedLines(
        double fontSize,
        double maxWidth,
        out double totalHeight,
        out double maxLineWidth)
    {
        var result = new List<SpacedLine>();
        var lineRatio = LineHeightRatio > 0.5 ? LineHeightRatio : 1.25;
        var lineStep = fontSize * lineRatio;
        var spacing = LetterSpacing;
        var spaceAdvance = CreateSingleRunFormattedText(" ", fontSize, FontWeight).WidthIncludingTrailingWhitespace + spacing;

        var paragraphs = SplitParagraphs(Text ?? string.Empty);
        maxLineWidth = 0.0;

        foreach (var paragraph in paragraphs)
        {
            if (string.IsNullOrWhiteSpace(paragraph))
            {
                result.Add(new SpacedLine(string.Empty, 0.0));
                continue;
            }

            var words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var currentLine = string.Empty;
            var currentWidth = 0.0;

            foreach (var word in words)
            {
                var wordWidth = MeasureLetterSpacedStringWidth(word, fontSize, FontWeight, spacing);

                if (string.IsNullOrEmpty(currentLine))
                {
                    currentLine = word;
                    currentWidth = wordWidth;
                }
                else
                {
                    var candidateWidth = currentWidth + spaceAdvance + wordWidth;
                    if (!double.IsInfinity(maxWidth) && candidateWidth > maxWidth)
                    {
                        result.Add(new SpacedLine(currentLine, currentWidth));
                        if (currentWidth > maxLineWidth) maxLineWidth = currentWidth;
                        currentLine = word;
                        currentWidth = wordWidth;
                    }
                    else
                    {
                        currentLine = $"{currentLine} {word}";
                        currentWidth = candidateWidth;
                    }
                }
            }

            if (!string.IsNullOrEmpty(currentLine))
            {
                result.Add(new SpacedLine(currentLine, currentWidth));
                if (currentWidth > maxLineWidth) maxLineWidth = currentWidth;
            }
        }

        totalHeight = result.Count > 0 ? result.Count * lineStep : 0.0;
        return result;
    }

    private Geometry BuildWordEmphasisGeometry(double fontSize, double innerWidth, double innerHeight, double margin)
    {
        var lines = LayoutWordEmphasisLines(fontSize, innerWidth, out var totalHeight, out _);
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        var spacing = LetterSpacing > 0.05 ? LetterSpacing : 0.0;

        var currentY = margin + Math.Max(0.0, (innerHeight - totalHeight) / 2.0);

        foreach (var line in lines)
        {
            var x = ComputeAlignedX(margin, innerWidth, line.Width);

            for (var i = 0; i < line.Tokens.Count; i++)
            {
                var token = line.Tokens[i];
                var tokenY = currentY + (line.MaxBaseline - token.Baseline);

                if (spacing > 0.05)
                {
                    var charX = x;
                    for (var c = 0; c < token.DisplayText.Length; c++)
                    {
                        var charFt = CreateSingleRunFormattedText(token.DisplayText[c].ToString(), token.FontSize, token.Weight);
                        var charGeom = charFt.BuildGeometry(new Point(charX, tokenY));
                        if (!charGeom.IsEmpty())
                        {
                            group.Children.Add(charGeom);
                        }

                        charX += charFt.WidthIncludingTrailingWhitespace + spacing;
                    }
                }
                else
                {
                    var tokenFt = CreateSingleRunFormattedText(token.DisplayText, token.FontSize, token.Weight);
                    var tokenGeom = tokenFt.BuildGeometry(new Point(x, tokenY));
                    if (!tokenGeom.IsEmpty())
                    {
                        group.Children.Add(tokenGeom);
                    }
                }

                x += token.Width;
                if (i < line.Tokens.Count - 1)
                {
                    x += line.SpaceWidth;
                }
            }

            currentY += line.Height;
        }

        return group;
    }

    private List<EmphasisLine> LayoutWordEmphasisLines(
        double baseFontSize,
        double maxWidth,
        out double totalHeight,
        out double maxLineWidth)
    {
        var result = new List<EmphasisLine>();
        var lineRatio = LineHeightRatio > 0.5 ? LineHeightRatio : 1.25;
        var spacing = LetterSpacing > 0.05 ? LetterSpacing : 0.0;

        var emphasisFontSize = baseFontSize * 1.25;
        var secondaryFontSize = Math.Max(8.0, baseFontSize * 0.88);
        var defaultLineHeight = emphasisFontSize * lineRatio;
        var spaceWidth = CreateSingleRunFormattedText(" ", baseFontSize, FontWeights.Normal).WidthIncludingTrailingWhitespace + spacing;

        var paragraphs = SplitParagraphs(Text ?? string.Empty);
        maxLineWidth = 0.0;
        totalHeight = 0.0;

        foreach (var paragraph in paragraphs)
        {
            if (string.IsNullOrWhiteSpace(paragraph))
            {
                var emptyLine = new EmphasisLine(new List<EmphasisToken>(), 0.0, baseFontSize * lineRatio, 0.0, spaceWidth);
                result.Add(emptyLine);
                totalHeight += emptyLine.Height;
                continue;
            }

            var words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var currentTokens = new List<EmphasisToken>();
            var currentWidth = 0.0;
            var currentMaxBaseline = 0.0;
            var currentMaxHeight = 0.0;

            foreach (var rawWord in words)
            {
                var isEmphasis = IsEmphasisWord(rawWord);
                var displayText = isEmphasis ? rawWord.ToUpperInvariant() : rawWord;
                var tokenFontSize = isEmphasis ? emphasisFontSize : secondaryFontSize;
                var tokenWeight = isEmphasis ? FontWeights.ExtraBold : FontWeights.Light;

                var sampleFt = CreateSingleRunFormattedText(displayText, tokenFontSize, tokenWeight);
                var tokenWidth = spacing > 0.05
                    ? MeasureLetterSpacedStringWidth(displayText, tokenFontSize, tokenWeight, spacing)
                    : sampleFt.WidthIncludingTrailingWhitespace;

                var token = new EmphasisToken(displayText, tokenFontSize, tokenWeight, tokenWidth, sampleFt.Baseline, sampleFt.Height);

                if (currentTokens.Count == 0)
                {
                    currentTokens.Add(token);
                    currentWidth = token.Width;
                    currentMaxBaseline = token.Baseline;
                    currentMaxHeight = token.Height;
                }
                else
                {
                    var candidateWidth = currentWidth + spaceWidth + token.Width;
                    if (!double.IsInfinity(maxWidth) && candidateWidth > maxWidth)
                    {
                        var lineH = Math.Max(defaultLineHeight, currentMaxHeight * 1.08);
                        result.Add(new EmphasisLine(currentTokens, currentWidth, lineH, currentMaxBaseline, spaceWidth));
                        if (currentWidth > maxLineWidth) maxLineWidth = currentWidth;
                        totalHeight += lineH;

                        currentTokens = new List<EmphasisToken> { token };
                        currentWidth = token.Width;
                        currentMaxBaseline = token.Baseline;
                        currentMaxHeight = token.Height;
                    }
                    else
                    {
                        currentTokens.Add(token);
                        currentWidth = candidateWidth;
                        if (token.Baseline > currentMaxBaseline) currentMaxBaseline = token.Baseline;
                        if (token.Height > currentMaxHeight) currentMaxHeight = token.Height;
                    }
                }
            }

            if (currentTokens.Count > 0)
            {
                var lineH = Math.Max(defaultLineHeight, currentMaxHeight * 1.08);
                result.Add(new EmphasisLine(currentTokens, currentWidth, lineH, currentMaxBaseline, spaceWidth));
                if (currentWidth > maxLineWidth) maxLineWidth = currentWidth;
                totalHeight += lineH;
            }
        }

        return result;
    }

    private static bool IsEmphasisWord(string word)
    {
        var cleaned = word.Trim(PunctuationTrimChars);
        if (string.IsNullOrEmpty(cleaned))
        {
            return false;
        }

        return WorshipKeywords.Contains(cleaned) || cleaned.Length >= 6;
    }

    private double MeasureLetterSpacedStringWidth(string text, double fontSize, FontWeight weight, double spacing)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0.0;
        }

        var width = 0.0;
        for (var i = 0; i < text.Length; i++)
        {
            var charFt = CreateSingleRunFormattedText(text[i].ToString(), fontSize, weight);
            width += charFt.WidthIncludingTrailingWhitespace;
            if (i < text.Length - 1)
            {
                width += spacing;
            }
        }

        return width;
    }

    private double ComputeAlignedX(double margin, double innerWidth, double lineWidth)
    {
        return TextAlignment switch
        {
            TextAlignment.Right => margin + Math.Max(0.0, innerWidth - lineWidth),
            TextAlignment.Center => margin + Math.Max(0.0, (innerWidth - lineWidth) / 2.0),
            _ => margin
        };
    }

    private static string[] SplitParagraphs(string text)
    {
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
    }

    private FormattedText CreateFormattedText(string text, double fontSize, double maxWidth, FontWeight weight)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (dpi <= 0)
        {
            dpi = 1.0;
        }

        var typeface = new Typeface(
            FontFamily ?? new FontFamily("Segoe UI"),
            FontStyle,
            weight,
            FontStretches.Normal);

        var formattedText = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            Brushes.White,
            dpi)
        {
            TextAlignment = TextAlignment,
            Trimming = TextTrimming.None
        };

        if (!double.IsInfinity(maxWidth) && maxWidth > 0)
        {
            formattedText.MaxTextWidth = maxWidth;
        }

        var lineRatio = LineHeightRatio > 0.5 ? LineHeightRatio : 1.25;
        formattedText.LineHeight = fontSize * lineRatio;

        return formattedText;
    }

    private FormattedText CreateSingleRunFormattedText(string text, double fontSize, FontWeight weight)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (dpi <= 0)
        {
            dpi = 1.0;
        }

        var typeface = new Typeface(
            FontFamily ?? new FontFamily("Segoe UI"),
            FontStyle,
            weight,
            FontStretches.Normal);

        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            Brushes.White,
            dpi)
        {
            TextAlignment = TextAlignment.Left,
            Trimming = TextTrimming.None
        };
    }

    private double GetSafePadding()
    {
        var strokePad = Math.Max(0.0, StrokeThickness);
        var shadowPad = DropShadowEnabled ? 6.0 : 0.0;
        return strokePad + shadowPad + 2.0;
    }

    private readonly record struct SpacedLine(string Text, double Width);

    private readonly record struct EmphasisToken(
        string DisplayText,
        double FontSize,
        FontWeight Weight,
        double Width,
        double Baseline,
        double Height);

    private readonly record struct EmphasisLine(
        List<EmphasisToken> Tokens,
        double Width,
        double Height,
        double MaxBaseline,
        double SpaceWidth);
}
