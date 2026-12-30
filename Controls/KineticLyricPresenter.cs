using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using ChurchStage.Models;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using FontStyle = System.Windows.FontStyle;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace ChurchStage.Controls;

/// <summary>
/// Kontrol penyaji lirik kinetik bergaya editorial modern dengan animasi masuk kata bertahap,
/// penekanan kata hero (*kata*), dorongan kamera lembut, dan auto-fit Viewbox tanpa terpotong.
/// </summary>
public class KineticLyricPresenter : Grid
{
    private static readonly Regex HeroSpanRegex = new(@"\*([^*]+)\*", RegexOptions.Compiled);

    private static readonly HashSet<string> WorshipKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "TUHAN", "YESUS", "ALLAH", "KASIH", "BAIK", "RENCANA", "RANCANGAN", "HARAPAN",
        "IMAN", "MULIA", "KUASA", "KEKAL", "TERANG", "DAMAI", "SURGA",
        "RAJA", "BAPA", "ROH", "HIDUP", "KARYA", "JANJI", "PERCAYA",
        "KUPERCAYA", "SEGALANYA", "SEGALA", "KEBAIKAN", "BESAR", "KUDUS", "SETIA"
    };

    private static readonly char[] PunctuationTrimChars =
        { ',', '.', '!', '?', ';', ':', '"', '\'', '(', ')', '[', ']', '—', '–', '-' };

    private static readonly Brush ConnectorFillBrush;
    private static readonly PropertyPath ScaleXPath = new("(UIElement.RenderTransform).(TransformGroup.Children)[0].(ScaleTransform.ScaleX)");
    private static readonly PropertyPath ScaleYPath = new("(UIElement.RenderTransform).(TransformGroup.Children)[0].(ScaleTransform.ScaleY)");
    private static readonly PropertyPath TranslateYPath = new("(UIElement.RenderTransform).(TransformGroup.Children)[1].(TranslateTransform.Y)");
    private static readonly PropertyPath OpacityPath = new(OpacityProperty);

    private readonly Viewbox _fitViewbox;
    private readonly StackPanel _linesContainer;
    private readonly List<Storyboard> _activeStoryboards = new();

    static KineticLyricPresenter()
    {
        var connector = new SolidColorBrush(Color.FromArgb(238, 243, 244, 246));
        connector.Freeze();
        ConnectorFillBrush = connector;
    }

    public KineticLyricPresenter()
    {
        ClipToBounds = false;

        _linesContainer = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = CreateTransformGroup()
        };

        _fitViewbox = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _linesContainer
        };

        Children.Add(_fitViewbox);
        Unloaded += (_, _) => StopActiveStoryboards();
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty MotionPresetProperty = DependencyProperty.Register(
        nameof(MotionPreset),
        typeof(KineticMotionPreset),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(KineticMotionPreset.EditorialKinetic, OnVisualPropertyChanged));

    public static readonly DependencyProperty FontScaleProperty = DependencyProperty.Register(
        nameof(FontScale),
        typeof(double),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(1.0, OnVisualPropertyChanged));

    public static readonly DependencyProperty AnimationSpeedProperty = DependencyProperty.Register(
        nameof(AnimationSpeed),
        typeof(double),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(1.0, OnVisualPropertyChanged));

    public static readonly DependencyProperty TextAlignmentProperty = DependencyProperty.Register(
        nameof(TextAlignment),
        typeof(TextAlignment),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(TextAlignment.Center, OnVisualPropertyChanged));

    public static readonly DependencyProperty AccentWordHighlightProperty = DependencyProperty.Register(
        nameof(AccentWordHighlight),
        typeof(bool),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(true, OnVisualPropertyChanged));

    public static readonly DependencyProperty FontFamilyProperty = DependencyProperty.Register(
        nameof(FontFamily),
        typeof(FontFamily),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(new FontFamily("Segoe UI"), OnVisualPropertyChanged));

    public static readonly DependencyProperty BaseFontSizeProperty = DependencyProperty.Register(
        nameof(BaseFontSize),
        typeof(double),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(72.0, OnVisualPropertyChanged));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness),
        typeof(double),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(2.5, OnVisualPropertyChanged));

    public static readonly DependencyProperty DropShadowEnabledProperty = DependencyProperty.Register(
        nameof(DropShadowEnabled),
        typeof(bool),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(true, OnVisualPropertyChanged));

    public static readonly DependencyProperty RenderVersionProperty = DependencyProperty.Register(
        nameof(RenderVersion),
        typeof(int),
        typeof(KineticLyricPresenter),
        new PropertyMetadata(0, OnVisualPropertyChanged));

    /// <summary>
    /// Teks lirik yang akan disajikan (mendukung penanda *kata hero* dan pemisah baris \n atau " / ").
    /// </summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>
    /// Preset animasi kinetik aktif untuk slide ini.
    /// </summary>
    public KineticMotionPreset MotionPreset
    {
        get => (KineticMotionPreset)GetValue(MotionPresetProperty);
        set => SetValue(MotionPresetProperty, value);
    }

    /// <summary>
    /// Skala ukuran font relatif terhadap BaseFontSize (default: 1.0).
    /// </summary>
    public double FontScale
    {
        get => (double)GetValue(FontScaleProperty);
        set => SetValue(FontScaleProperty, value);
    }

    /// <summary>
    /// Pengali kecepatan animasi (0.5 sampai 2.0, default: 1.0).
    /// </summary>
    public double AnimationSpeed
    {
        get => (double)GetValue(AnimationSpeedProperty);
        set => SetValue(AnimationSpeedProperty, value);
    }

    /// <summary>
    /// Perataan horizontal baris lirik (default: Center).
    /// </summary>
    public TextAlignment TextAlignment
    {
        get => (TextAlignment)GetValue(TextAlignmentProperty);
        set => SetValue(TextAlignmentProperty, value);
    }

    /// <summary>
    /// Menentukan apakah kata kunci/hero ditonjolkan dengan tipografi besar dan tebal.
    /// </summary>
    public bool AccentWordHighlight
    {
        get => (bool)GetValue(AccentWordHighlightProperty);
        set => SetValue(AccentWordHighlightProperty, value);
    }

    /// <summary>
    /// Keluarga font utama untuk teks lirik.
    /// </summary>
    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    /// <summary>
    /// Ukuran font dasar dalam satuan DIP (default: 72.0).
    /// </summary>
    public double BaseFontSize
    {
        get => (double)GetValue(BaseFontSizeProperty);
        set => SetValue(BaseFontSizeProperty, value);
    }

    /// <summary>
    /// Ketebalan garis tepi (outline) teks (default: 2.5).
    /// </summary>
    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    /// <summary>
    /// Menentukan apakah bayangan jatuh dan pendaran emas-putih diaktifkan.
    /// </summary>
    public bool DropShadowEnabled
    {
        get => (bool)GetValue(DropShadowEnabledProperty);
        set => SetValue(DropShadowEnabledProperty, value);
    }

    /// <summary>
    /// Penghitung versi render untuk memicu ulang animasi meskipun teks sama.
    /// </summary>
    public int RenderVersion
    {
        get => (int)GetValue(RenderVersionProperty);
        set => SetValue(RenderVersionProperty, value);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is KineticLyricPresenter presenter)
        {
            presenter.RebuildAndAnimate();
        }
    }

    private void StopActiveStoryboards()
    {
        foreach (var storyboard in _activeStoryboards)
        {
            try
            {
                storyboard.Stop(this);
                storyboard.Remove(this);
            }
            catch
            {
                // Abaikan jika elemen target sudah dilepas dari visual tree.
            }
        }

        _activeStoryboards.Clear();
    }

    private void RebuildAndAnimate()
    {
        StopActiveStoryboards();
        _linesContainer.Children.Clear();
        _linesContainer.RenderTransform = CreateTransformGroup();
        _linesContainer.Opacity = 1.0;

        var horizontalAlignment = MapHorizontalAlignment(TextAlignment);
        _fitViewbox.HorizontalAlignment = horizontalAlignment;
        _linesContainer.HorizontalAlignment = horizontalAlignment;

        if (string.IsNullOrWhiteSpace(Text))
        {
            return;
        }

        var lines = SplitLines(Text);
        var scale = Math.Clamp(FontScale, 0.5, 2.0);
        var baseSize = Math.Max(16.0, BaseFontSize);
        var fontFamily = FontFamily ?? new FontFamily("Segoe UI");
        var wordElements = new List<FrameworkElement>();

        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                _linesContainer.Children.Add(new Border { Height = baseSize * 0.35 * scale });
                continue;
            }

            var tokens = ParseLineTokens(rawLine, AccentWordHighlight);
            if (tokens.Count == 0)
            {
                continue;
            }

            var linePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = horizontalAlignment,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, baseSize * 0.06 * scale, 0, baseSize * 0.06 * scale)
            };

            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                var wordControl = BuildWordControl(token, baseSize, scale, fontFamily, i == tokens.Count - 1);
                linePanel.Children.Add(wordControl);
                wordElements.Add(wordControl);
            }

            _linesContainer.Children.Add(linePanel);
        }

        if (wordElements.Count == 0)
        {
            return;
        }

        StartAnimations(wordElements);
    }

    private FrameworkElement BuildWordControl(
        WordToken token,
        double baseSize,
        double scale,
        FontFamily fontFamily,
        bool isLastInLine)
    {
        double wordFontSize;
        FontWeight wordWeight;
        FontStyle wordStyle;
        double letterSpacing;
        string displayText;
        Brush fillBrush;

        if (AccentWordHighlight)
        {
            if (token.IsHero)
            {
                wordFontSize = baseSize * 1.38 * scale;
                wordWeight = FontWeights.Black;
                wordStyle = FontStyles.Normal;
                letterSpacing = 1.2;
                displayText = token.Text.ToUpperInvariant();
                fillBrush = Brushes.White;
            }
            else
            {
                wordFontSize = baseSize * 0.78 * scale;
                wordWeight = FontWeights.Light;
                wordStyle = MotionPreset == KineticMotionPreset.EditorialKinetic
                    ? FontStyles.Italic
                    : FontStyles.Normal;
                letterSpacing = MotionPreset == KineticMotionPreset.EditorialKinetic ? 1.8 : 0.6;
                displayText = token.Text;
                fillBrush = ConnectorFillBrush;
            }
        }
        else
        {
            wordFontSize = baseSize * scale;
            wordWeight = FontWeights.Bold;
            wordStyle = FontStyles.Normal;
            letterSpacing = 0.0;
            displayText = token.Text;
            fillBrush = Brushes.White;
        }

        var outlined = new OutlinedTextBlock
        {
            Text = displayText,
            FontFamily = fontFamily,
            FontWeight = wordWeight,
            FontStyle = wordStyle,
            MaxFontSize = wordFontSize,
            MinFontSize = Math.Max(12.0, wordFontSize * 0.5),
            AutoFit = false,
            Fill = fillBrush,
            Stroke = Brushes.Black,
            StrokeThickness = Math.Max(0.0, StrokeThickness),
            DropShadowEnabled = DropShadowEnabled,
            LetterSpacing = letterSpacing,
            TextAlignment = TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, isLastInLine ? 0 : Math.Max(12.0, baseSize * 0.24 * scale), 0),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = CreateTransformGroup()
        };

        // Berikan pendaran luar putih-emas halus untuk kata hero saat bayangan aktif.
        if (AccentWordHighlight && token.IsHero && DropShadowEnabled)
        {
            var glow = new DropShadowEffect
            {
                Color = Color.FromRgb(255, 232, 163),
                BlurRadius = 22,
                ShadowDepth = 0,
                Opacity = 0.65
            };
            glow.Freeze();
            outlined.Effect = glow;
        }

        return outlined;
    }

    private void StartAnimations(List<FrameworkElement> wordElements)
    {
        var speed = Math.Clamp(AnimationSpeed, 0.5, 2.0);
        var entranceStoryboard = new Storyboard();

        switch (MotionPreset)
        {
            case KineticMotionPreset.EditorialKinetic:
                BuildStaggeredEntrance(
                    entranceStoryboard,
                    wordElements,
                    startScale: 0.82,
                    startTranslateY: 32.0,
                    durationMs: 420.0 / speed,
                    staggerMs: 65.0 / speed,
                    easing: new CubicEase { EasingMode = EasingMode.EaseOut });
                StartStoryboard(entranceStoryboard);
                StartContinuousDrift(
                    targetScale: 1.06,
                    scaleDurationSec: 16.0 / speed,
                    floatAmplitudeY: 6.0,
                    floatDurationSec: 6.0 / speed);
                break;

            case KineticMotionPreset.BeatPunch:
                BuildStaggeredEntrance(
                    entranceStoryboard,
                    wordElements,
                    startScale: 0.65,
                    startTranslateY: 16.0,
                    durationMs: 340.0 / speed,
                    staggerMs: 45.0 / speed,
                    easing: new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 });
                StartStoryboard(entranceStoryboard);
                StartContinuousDrift(
                    targetScale: 1.035,
                    scaleDurationSec: 1.4 / speed,
                    floatAmplitudeY: 0.0,
                    floatDurationSec: 0.0);
                break;

            case KineticMotionPreset.CleanWorship:
                BuildStaggeredEntrance(
                    entranceStoryboard,
                    wordElements,
                    startScale: 1.0,
                    startTranslateY: 18.0,
                    durationMs: 480.0 / speed,
                    staggerMs: 75.0 / speed,
                    easing: new CubicEase { EasingMode = EasingMode.EaseOut });
                StartStoryboard(entranceStoryboard);
                StartContinuousDrift(
                    targetScale: 1.03,
                    scaleDurationSec: 18.0 / speed,
                    floatAmplitudeY: 0.0,
                    floatDurationSec: 0.0);
                break;

            case KineticMotionPreset.StaticClassic:
            default:
                _linesContainer.Opacity = 0.0;
                var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200.0 / speed))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(fade, _linesContainer);
                Storyboard.SetTargetProperty(fade, OpacityPath);
                entranceStoryboard.Children.Add(fade);
                StartStoryboard(entranceStoryboard);
                break;
        }
    }

    private static void BuildStaggeredEntrance(
        Storyboard storyboard,
        List<FrameworkElement> wordElements,
        double startScale,
        double startTranslateY,
        double durationMs,
        double staggerMs,
        IEasingFunction easing)
    {
        var duration = TimeSpan.FromMilliseconds(Math.Max(60.0, durationMs));

        for (var i = 0; i < wordElements.Count; i++)
        {
            var element = wordElements[i];
            var beginTime = TimeSpan.FromMilliseconds(i * staggerMs);

            element.Opacity = 0.0;
            if (element.RenderTransform is TransformGroup group && group.Children.Count >= 2)
            {
                if (group.Children[0] is ScaleTransform sc)
                {
                    sc.ScaleX = startScale;
                    sc.ScaleY = startScale;
                }

                if (group.Children[1] is TranslateTransform tr)
                {
                    tr.Y = startTranslateY;
                }
            }

            var opacityAnim = new DoubleAnimation(0.0, 1.0, duration)
            {
                BeginTime = beginTime,
                EasingFunction = easing
            };
            Storyboard.SetTarget(opacityAnim, element);
            Storyboard.SetTargetProperty(opacityAnim, OpacityPath);
            storyboard.Children.Add(opacityAnim);

            if (Math.Abs(startScale - 1.0) > 0.001)
            {
                var scaleXAnim = new DoubleAnimation(startScale, 1.0, duration)
                {
                    BeginTime = beginTime,
                    EasingFunction = easing
                };
                Storyboard.SetTarget(scaleXAnim, element);
                Storyboard.SetTargetProperty(scaleXAnim, ScaleXPath);
                storyboard.Children.Add(scaleXAnim);

                var scaleYAnim = new DoubleAnimation(startScale, 1.0, duration)
                {
                    BeginTime = beginTime,
                    EasingFunction = easing
                };
                Storyboard.SetTarget(scaleYAnim, element);
                Storyboard.SetTargetProperty(scaleYAnim, ScaleYPath);
                storyboard.Children.Add(scaleYAnim);
            }

            if (Math.Abs(startTranslateY) > 0.01)
            {
                var translateAnim = new DoubleAnimation(startTranslateY, 0.0, duration)
                {
                    BeginTime = beginTime,
                    EasingFunction = easing
                };
                Storyboard.SetTarget(translateAnim, element);
                Storyboard.SetTargetProperty(translateAnim, TranslateYPath);
                storyboard.Children.Add(translateAnim);
            }
        }
    }

    private void StartContinuousDrift(
        double targetScale,
        double scaleDurationSec,
        double floatAmplitudeY,
        double floatDurationSec)
    {
        var driftStoryboard = new Storyboard();
        var sineEase = new SineEase { EasingMode = EasingMode.EaseInOut };

        if (scaleDurationSec > 0 && Math.Abs(targetScale - 1.0) > 0.001)
        {
            var scaleDur = TimeSpan.FromSeconds(scaleDurationSec);

            var scaleX = new DoubleAnimation(1.0, targetScale, scaleDur)
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = sineEase
            };
            Storyboard.SetTarget(scaleX, _linesContainer);
            Storyboard.SetTargetProperty(scaleX, ScaleXPath);
            driftStoryboard.Children.Add(scaleX);

            var scaleY = new DoubleAnimation(1.0, targetScale, scaleDur)
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = sineEase
            };
            Storyboard.SetTarget(scaleY, _linesContainer);
            Storyboard.SetTargetProperty(scaleY, ScaleYPath);
            driftStoryboard.Children.Add(scaleY);
        }

        if (floatDurationSec > 0 && floatAmplitudeY > 0.01)
        {
            var floatAnim = new DoubleAnimation(-floatAmplitudeY, floatAmplitudeY, TimeSpan.FromSeconds(floatDurationSec))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = sineEase
            };
            Storyboard.SetTarget(floatAnim, _linesContainer);
            Storyboard.SetTargetProperty(floatAnim, TranslateYPath);
            driftStoryboard.Children.Add(floatAnim);
        }

        if (driftStoryboard.Children.Count > 0)
        {
            StartStoryboard(driftStoryboard);
        }
    }

    private void StartStoryboard(Storyboard storyboard)
    {
        _activeStoryboards.Add(storyboard);
        storyboard.Begin(this, isControllable: true);
    }

    private static TransformGroup CreateTransformGroup()
    {
        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(1.0, 1.0));
        group.Children.Add(new TranslateTransform(0.0, 0.0));
        return group;
    }

    private static HorizontalAlignment MapHorizontalAlignment(TextAlignment alignment)
    {
        return alignment switch
        {
            TextAlignment.Left => HorizontalAlignment.Left,
            TextAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };
    }

    private static List<string> SplitLines(string text)
    {
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var rawLines = normalized.Split('\n');
        var result = new List<string>(rawLines.Length);

        foreach (var raw in rawLines)
        {
            if (raw.Contains(" / ", StringComparison.Ordinal))
            {
                var parts = raw.Split(" / ", StringSplitOptions.None);
                foreach (var part in parts)
                {
                    result.Add(part.Trim());
                }
            }
            else
            {
                result.Add(raw.Trim());
            }
        }

        return result;
    }

    private static List<WordToken> ParseLineTokens(string line, bool allowAutoPromote)
    {
        var tokens = new List<WordToken>();
        var matches = HeroSpanRegex.Matches(line);
        var hasExplicitHero = matches.Count > 0;

        if (hasExplicitHero)
        {
            var lastIndex = 0;
            foreach (Match match in matches)
            {
                if (match.Index > lastIndex)
                {
                    AppendWords(tokens, line.Substring(lastIndex, match.Index - lastIndex), isHero: false);
                }

                AppendWords(tokens, match.Groups[1].Value, isHero: true);
                lastIndex = match.Index + match.Length;
            }

            if (lastIndex < line.Length)
            {
                AppendWords(tokens, line.Substring(lastIndex), isHero: false);
            }
        }
        else
        {
            // Bersihkan tanda '*' tunggal yang tidak berpasangan agar tidak tampil mentah di layar.
            var cleanedLine = line.Replace("*", string.Empty);
            var words = cleanedLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var word in words)
            {
                var isHero = allowAutoPromote && IsAutoHeroWord(word);
                tokens.Add(new WordToken(word, isHero));
            }
        }

        return tokens;
    }

    private static void AppendWords(List<WordToken> target, string segment, bool isHero)
    {
        var cleaned = segment.Replace("*", string.Empty);
        var words = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var word in words)
        {
            target.Add(new WordToken(word, isHero));
        }
    }

    private static bool IsAutoHeroWord(string word)
    {
        var cleaned = word.Trim(PunctuationTrimChars);
        if (string.IsNullOrEmpty(cleaned))
        {
            return false;
        }

        return WorshipKeywords.Contains(cleaned) || cleaned.Length >= 6;
    }

    private readonly record struct WordToken(string Text, bool IsHero);
}
