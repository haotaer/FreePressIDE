using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace FreePressIde.Editing
{
    // ── Color Decorator ───────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/colorPicker/browser/colorDecorations.ts
    // 在代码中检测颜色字面量并在行尾/行内显示色块

    public sealed class ColorMatch
    {
        public int Offset { get; set; }
        public int Length { get; set; }
        public Color Color { get; set; }
        public string OriginalText { get; set; }
        public ColorFormat Format { get; set; }
    }

    public enum ColorFormat
    {
        Hex, Rgb, Rgba, Hsl, Hsla, Named
    }

    public static class ColorDetector
    {
        // Hex: #RGB, #RGBA, #RRGGBB, #RRGGBBAA
        private static readonly Regex HexPattern = new Regex(
            @"#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{4}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})\b",
            RegexOptions.Compiled);

        // rgb(r, g, b) / rgba(r, g, b, a)
        private static readonly Regex RgbPattern = new Regex(
            @"rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(?:,\s*([0-9.]+)\s*)?\)",
            RegexOptions.Compiled);

        // hsl(h, s%, l%) / hsla(h, s%, l%, a)
        private static readonly Regex HslPattern = new Regex(
            @"hsla?\(\s*(\d{1,3})\s*,\s*(\d{1,3})%\s*,\s*(\d{1,3})%\s*(?:,\s*([0-9.]+)\s*)?\)",
            RegexOptions.Compiled);

        // Named colors
        private static readonly Dictionary<string, Color> NamedColors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["red"] = Colors.Red, ["green"] = Colors.Green, ["blue"] = Colors.Blue,
            ["white"] = Colors.White, ["black"] = Colors.Black, ["gray"] = Colors.Gray,
            ["grey"] = Colors.Gray, ["yellow"] = Colors.Yellow, ["orange"] = Colors.Orange,
            ["purple"] = Colors.Purple, ["pink"] = Colors.Pink, ["brown"] = Colors.Brown,
            ["cyan"] = Colors.Cyan, ["magenta"] = Colors.Magenta, ["lime"] = Colors.Lime,
            ["olive"] = Colors.Olive, ["navy"] = Colors.Navy, ["teal"] = Colors.Teal,
            ["silver"] = Colors.Silver, ["maroon"] = Colors.Maroon, ["aqua"] = Colors.Aqua,
            ["fuchsia"] = Colors.Fuchsia, ["transparent"] = Color.FromArgb(0, 255, 255, 255),
            ["gold"] = Colors.Gold, ["indigo"] = Colors.Indigo, ["violet"] = Colors.Violet,
            ["salmon"] = Colors.Salmon, ["coral"] = Colors.Coral, ["tan"] = Colors.Tan,
        };

        public static List<ColorMatch> Detect(string text)
        {
            var results = new List<ColorMatch>();

            foreach (Match m in HexPattern.Matches(text))
            {
                var color = ParseHex(m.Groups[1].Value);
                if (color.HasValue)
                    results.Add(new ColorMatch
                    {
                        Offset = m.Index,
                        Length = m.Length,
                        Color = color.Value,
                        OriginalText = m.Value,
                        Format = ColorFormat.Hex
                    });
            }

            foreach (Match m in RgbPattern.Matches(text))
            {
                int r = int.Parse(m.Groups[1].Value);
                int g = int.Parse(m.Groups[2].Value);
                int b = int.Parse(m.Groups[3].Value);
                byte a = 255;
                if (m.Groups[4].Success)
                    a = (byte)(Math.Clamp(double.Parse(m.Groups[4].Value), 0, 1) * 255);
                if (r <= 255 && g <= 255 && b <= 255)
                    results.Add(new ColorMatch
                    {
                        Offset = m.Index,
                        Length = m.Length,
                        Color = Color.FromArgb(a, (byte)r, (byte)g, (byte)b),
                        OriginalText = m.Value,
                        Format = ColorFormat.Rgba
                    });
            }

            foreach (Match m in HslPattern.Matches(text))
            {
                double h = double.Parse(m.Groups[1].Value) % 360;
                double s = double.Parse(m.Groups[2].Value) / 100.0;
                double l = double.Parse(m.Groups[3].Value) / 100.0;
                byte a = 255;
                if (m.Groups[4].Success)
                    a = (byte)(Math.Clamp(double.Parse(m.Groups[4].Value), 0, 1) * 255);
                var color = HslToRgb(h, s, l, a);
                results.Add(new ColorMatch
                {
                    Offset = m.Index,
                    Length = m.Length,
                    Color = color,
                    OriginalText = m.Value,
                    Format = ColorFormat.Hsla
                });
            }

            // Named colors (word boundary match)
            foreach (var kv in NamedColors)
            {
                int idx = 0;
                while (idx < text.Length)
                {
                    int pos = text.IndexOf(kv.Key, idx, StringComparison.OrdinalIgnoreCase);
                    if (pos < 0) break;
                    // Check word boundaries
                    bool leftOk = pos == 0 || !char.IsLetterOrDigit(text[pos - 1]);
                    bool rightOk = pos + kv.Key.Length >= text.Length || !char.IsLetterOrDigit(text[pos + kv.Key.Length]);
                    if (leftOk && rightOk)
                    {
                        results.Add(new ColorMatch
                        {
                            Offset = pos,
                            Length = kv.Key.Length,
                            Color = kv.Value,
                            OriginalText = text.Substring(pos, kv.Key.Length),
                            Format = ColorFormat.Named
                        });
                    }
                    idx = pos + 1;
                }
            }

            return results;
        }

        private static Color? ParseHex(string hex)
        {
            try
            {
                return hex.Length switch
                {
                    3 => Color.FromRgb(
                        (byte)(Convert.ToByte(hex.Substring(0, 1), 16) * 17),
                        (byte)(Convert.ToByte(hex.Substring(1, 1), 16) * 17),
                        (byte)(Convert.ToByte(hex.Substring(2, 1), 16) * 17)),
                    4 => Color.FromArgb(
                        (byte)(Convert.ToByte(hex.Substring(3, 1), 16) * 17),
                        (byte)(Convert.ToByte(hex.Substring(0, 1), 16) * 17),
                        (byte)(Convert.ToByte(hex.Substring(1, 1), 16) * 17),
                        (byte)(Convert.ToByte(hex.Substring(2, 1), 16) * 17)),
                    6 => Color.FromRgb(
                        Convert.ToByte(hex.Substring(0, 2), 16),
                        Convert.ToByte(hex.Substring(2, 2), 16),
                        Convert.ToByte(hex.Substring(4, 2), 16)),
                    8 => Color.FromArgb(
                        Convert.ToByte(hex.Substring(6, 2), 16),
                        Convert.ToByte(hex.Substring(0, 2), 16),
                        Convert.ToByte(hex.Substring(2, 2), 16),
                        Convert.ToByte(hex.Substring(4, 2), 16)),
                    _ => null
                };
            }
            catch { return null; }
        }

        private static Color HslToRgb(double h, double s, double l, byte alpha)
        {
            double c = (1 - Math.Abs(2 * l - 1)) * s;
            double x = c * (1 - Math.Abs((h / 60) % 2 - 1));
            double m = l - c / 2;
            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromArgb(alpha,
                (byte)Math.Round((r + m) * 255),
                (byte)Math.Round((g + m) * 255),
                (byte)Math.Round((b + m) * 255));
        }
    }

    // ── Color Decoration Renderer ─────────────────────────────────────
    // 在编辑器行尾渲染颜色色块

    public sealed class ColorDecorationRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private List<ColorMatch> _matches = new List<ColorMatch>();
        private readonly DispatcherTimer _timer;
        public KnownLayer Layer => KnownLayer.Background;

        public ColorDecorationRenderer(TextEditor editor)
        {
            _editor = editor;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += (s, e) => Update();
            _editor.Document.TextChanged += (s, e) => _timer.Start();
            Update();
        }

        private void Update()
        {
            _timer.Stop();
            _matches = ColorDetector.Detect(_editor.Document.Text);
            _editor.TextArea.TextView.InvalidateLayer(Layer);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            foreach (var match in _matches)
            {
                var line = _editor.Document.GetLineByOffset(match.Offset);
                var vl = textView.GetVisualLine(line.LineNumber);
                if (vl == null) continue;

                // Draw color box at end of line
                var endPos = vl.GetVisualPosition(vl.Elements.Count - 1, VisualYPosition.TextBottom);
                var lineEnd = new Point(endPos.X + 20, endPos.Y - vl.Height + 2);
                var rect = new Rect(lineEnd.X + 8, lineEnd.Y, 12, 12);
                drawingContext.DrawRoundedRectangle(
                    new SolidColorBrush(match.Color),
                    new Pen(new SolidColorBrush(Color.FromRgb(80, 80, 80)), 0.5),
                    rect, 2, 2);
            }
        }
    }
}
