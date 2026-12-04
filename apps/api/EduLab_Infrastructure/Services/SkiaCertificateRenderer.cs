using EduLab_Application.Common;
using EduLab_Application.ServiceInterfaces;
using Microsoft.AspNetCore.Hosting;
using QRCoder;
using SkiaSharp;
using Svg.Skia;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Infrastructure.Services
{
    /// <summary>
    /// SkiaSharp + HarfBuzz + QRCoder infrastructure implementation of <see cref="ICertificateRenderer"/>.
    /// </summary>
    public class SkiaCertificateRenderer : ICertificateRenderer
    {
        private readonly IWebHostEnvironment _webHostEnvironment;
        private const int CanvasWidth = 1414;
        private const int CanvasHeight = 1000;

        public SkiaCertificateRenderer(IWebHostEnvironment webHostEnvironment)
        {
            _webHostEnvironment = webHostEnvironment;
        }

        public string GetCertificateFilePath(string code)
        {
            if (string.IsNullOrWhiteSpace(code) || code.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || code.Contains(".."))
                throw new ArgumentException("Invalid certificate code.", nameof(code));

            var root = Path.Combine(_webHostEnvironment.WebRootPath ?? Directory.GetCurrentDirectory(), "uploads", "certificates");
            return FileValidationHelper.ResolveSafePath(root, $"Certificate_{code}.png")
                ?? throw new ArgumentException("Invalid certificate path.", nameof(code));
        }

        public async Task<string> RenderCertificatePngAsync(
            string certificateCode,
            string studentName,
            string courseTitle,
            DateTime issuedDate,
            string verifyUrl,
            string language,
            string? instructorName = null,
            CancellationToken cancellationToken = default)
        {
            var templatePath = Path.Combine(_webHostEnvironment.ContentRootPath, "wwwroot", "templates", "certificate-template.svg");
            var svgContent = await File.ReadAllTextAsync(templatePath, cancellationToken);

            var fileName = $"Certificate_{certificateCode}.png";
            var folderPath = Path.Combine(_webHostEnvironment.WebRootPath ?? Directory.GetCurrentDirectory(), "uploads", "certificates");
            Directory.CreateDirectory(folderPath);
            var fullPath = Path.Combine(folderPath, fileName);

            await RenderPngAsync(svgContent, fullPath, studentName, courseTitle, issuedDate, certificateCode, verifyUrl, language, instructorName);
            return $"/uploads/certificates/{fileName}";
        }
        /// <summary>
        /// Renders the SVG design template to a bitmap, then draws the certificate texts
        /// (HarfBuzz-shaped, RTL-aware) and the QR code on top.
        /// </summary>
        private async Task RenderPngAsync(string svgContent, string pngFullPath, string studentName,
            string courseTitle, DateTime issuedDate, string certificateId, string verifyUrl, string language,
            string? instructorName = null)
        {
            using var svg = new SKSvg();
            svg.FromSvg(svgContent);

            using var colorSpace = SKColorSpace.CreateSrgb();
            var picture = svg.Picture ?? throw new InvalidOperationException("Failed to parse certificate SVG template.");
            using var bitmap = picture.ToBitmap(
                SKColors.White, 1f, 1f,
                SKColorType.Rgba8888, SKAlphaType.Unpremul, colorSpace);

            var fontsPath = Path.Combine(_webHostEnvironment.ContentRootPath, "wwwroot", "fonts");
            using var canvas = new SKCanvas(bitmap);

            DrawCertificateTexts(canvas, fontsPath, studentName, courseTitle, issuedDate, certificateId, language,
                instructorName ?? string.Empty);

            DrawQrCode(canvas, verifyUrl);

            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            await using (var fs = File.Create(pngFullPath))
            {
                data.SaveTo(fs);
            }
        }

        private void DrawCertificateTexts(SKCanvas canvas, string fontsPath, string studentName,
            string courseTitle, DateTime issuedDate, string certificateId, string language,
            string? instructorName = null)
        {
            var isArabic = (language ?? "en").StartsWith("ar");
            var culture = isArabic ? new CultureInfo("ar") : new CultureInfo("en");
            var dateText = issuedDate.ToString("dd MMMM yyyy", culture);

            var nameSize = FitNameFont(studentName);
            var courseSize = FitCourseFont(courseTitle);

            var nameHasArabic = studentName?.Any(IsArabicChar) ?? false;
            var courseHasArabic = courseTitle?.Any(IsArabicChar) ?? false;
            var nameFontFamily = nameHasArabic ? "Cairo" : "Inter";
            var courseFontFamily = courseHasArabic ? "Cairo" : "Inter";

            using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };

            // EL logo
            paint.Color = SKColors.White;
            DrawTextLine(canvas, "EL", 707, 133, CreateFont(fontsPath, "Inter", 700, 32), paint);

            // Small title line (blue, letterspaced)
            paint.Color = SKColor.Parse("#2563eb");
            DrawTextLine(canvas,
                isArabic ? "شهادة إتمام" : "CERTIFICATE OF COMPLETION",
                707, 235,
                CreateFont(fontsPath, isArabic ? "Cairo" : "Inter", 700, isArabic ? 24 : 20),
                paint, letterSpacing: isArabic ? 2 : 4);

            // Main title
            paint.Color = SKColor.Parse("#0a1628");
            DrawTextLine(canvas,
                isArabic ? "شهادة إتمام دورة تدريبية" : "Certificate of Completion",
                707, 280,
                CreateFont(fontsPath, isArabic ? "Cairo" : "Inter", 800, 34), paint);

            // Subtitle
            paint.Color = SKColor.Parse("#64748b");
            DrawTextLine(canvas,
                isArabic ? "تعلن منصة EducationLab التعليمية بأن الطالب/طالبة:" : "EduLab Academy certifies that the student:",
                707, 340,
                CreateFont(fontsPath, "Cairo", 600, 18), paint);

            // Student name
            paint.Color = SKColor.Parse("#0a1628");
            DrawTextLine(canvas, studentName ?? string.Empty, 707, 425, CreateFont(fontsPath, nameFontFamily, 800, nameSize), paint);

            // Course label
            paint.Color = SKColor.Parse("#64748b");
            DrawTextLine(canvas,
                isArabic ? "قد أتم بنجاح وكفاءة جميع متطلبات الدورة التدريبية:" : "has successfully completed all the requirements of the course:",
                707, 505,
                CreateFont(fontsPath, "Cairo", 600, 18), paint);

            // Course title
            paint.Color = SKColor.Parse("#2563eb");
            DrawTextLine(canvas, courseTitle ?? string.Empty, 707, 555, CreateFont(fontsPath, courseFontFamily, 700, courseSize), paint);

            // Issue date
            paint.Color = SKColor.Parse("#0a1628");
            DrawTextLine(canvas,
                isArabic ? $"تاريخ الإصدار: {dateText}" : $"Issue Date: {dateText}",
                707, 642,
                CreateFont(fontsPath, "Cairo", 700, 18), paint);

            // Certificate ID
            DrawTextLine(canvas,
                isArabic ? $"رقم الشهادة: {certificateId}" : $"Certificate ID: {certificateId}",
                707, 670,
                CreateFont(fontsPath, isArabic ? "Cairo" : "Inter", 700, 16), paint);

            // Left signature block
            DrawSignatureBlock(canvas, fontsPath, paint, 270, isArabic,
                isArabic ? "إدارة المنصة" : "Platform Management",
                "EduLab Management", "EduLab");

            // Right signature block (instructor's name in handwriting style)
            DrawSignatureBlock(canvas, fontsPath, paint, 1144, isArabic,
                isArabic ? "المحاضر / المدرب" : "Lead Instructor",
                isArabic ? "Lead Instructor" : "EduLab Academy",
                instructorName ?? string.Empty);
        }

        private static void DrawSignatureBlock(SKCanvas canvas, string fontsPath, SKPaint paint, float centerX,
            bool isArabic, string title, string sub, string handText)
        {
            const float maxWidth = 420f;
            const float baseSize = 28f;

            var text = string.IsNullOrEmpty(handText) ? "EduLab" : handText;
            var nameHasArabic = text.Any(IsArabicChar);

            CertFont hand;
            if (nameHasArabic)
            {
                hand = CreateFont(fontsPath, "Cairo", 700, baseSize);
            }
            else
            {
                var handTypeface = SKFontManager.Default.MatchFamily("Brush Script MT")
                    ?? SKFontManager.Default.MatchFamily("Segoe Script");
                hand = handTypeface != null
                    ? new CertFont(new SKFont(handTypeface, baseSize), null)
                    : CreateFont(fontsPath, "Cairo", 700, baseSize);
            }

            try
            {
                var measured = ShapeRun(text, hand, 0, nameHasArabic);
                if (measured.Width > maxWidth && measured.Width > 0)
                {
                    var scaledSize = baseSize * maxWidth / measured.Width;
                    if (nameHasArabic)
                    {
                        hand.Dispose();
                        hand = CreateFont(fontsPath, "Cairo", 700, scaledSize);
                    }
                    else
                    {
                        var handTypeface = SKFontManager.Default.MatchFamily("Brush Script MT")
                            ?? SKFontManager.Default.MatchFamily("Segoe Script");
                        var scaled = handTypeface != null
                            ? new CertFont(new SKFont(handTypeface, scaledSize), null)
                            : CreateFont(fontsPath, "Cairo", 700, scaledSize);
                        hand.Dispose();
                        hand = scaled;
                    }
                }

                paint.Color = SKColor.Parse("#1e3a8a");
                DrawTextLine(canvas, text, centerX, 755, hand, paint);
            }
            finally
            {
                hand.Dispose();
            }

            paint.Color = SKColor.Parse("#0a1628");
            using (var titleFont = CreateFont(fontsPath, "Cairo", 700, 14))
            {
                DrawTextLine(canvas, title, centerX, 795, titleFont, paint);
            }

            paint.Color = SKColor.Parse("#94a3b8");
            using (var subFont = CreateFont(fontsPath, "Cairo", 600, 12))
            {
                DrawTextLine(canvas, sub, centerX, 815, subFont, paint);
            }
        }

        private static CertFont CreateFont(string fontsPath, string family, int weight, float size)
        {
            var (typeface, usedPath) = CertificateTypefaceProvider.ResolveWithSource(family, weight, fontsPath);
            return new CertFont(new SKFont(typeface ?? SKTypeface.Default, size), usedPath);
        }

        private static void DrawQrCode(SKCanvas canvas, string verifyUrl)
        {
            using var qrGenerator = new QRCodeGenerator();
            using var qrData = qrGenerator.CreateQrCode(verifyUrl, QRCodeGenerator.ECCLevel.Q);
            using var qrCode = new PngByteQRCode(qrData);
            var pngBytes = qrCode.GetGraphic(20);

            using var skQr = SKBitmap.Decode(pngBytes);
            using var skQrImg = SKImage.FromBitmap(skQr);
            canvas.DrawImage(skQrImg, new SKRect(653, 726, 761, 834), SKSamplingOptions.Default);
        }

        // ---------------- Text rendering (HarfBuzz shaping + RTL) ----------------

        private sealed class CertFont : IDisposable
        {
            public CertFont(SKFont font, string? filePath)
            {
                Font = font;
                FilePath = filePath;
            }

            public SKFont Font { get; }
            public string? FilePath { get; }
            public void Dispose() => Font?.Dispose();
        }

        private static void DrawTextLine(SKCanvas canvas, string text, float centerX, float baselineY,
            CertFont certFont, SKPaint paint, float letterSpacing = 0)
        {
            var runs = SplitBidiRuns(text);
            var shaped = new List<(string Seg, bool IsArabic, List<(ushort Glyph, SKPoint Pos, float Advance)> Glyphs, float Width)>();

            foreach (var run in runs)
            {
                shaped.Add(ShapeRun(run.Seg, certFont, letterSpacing, run.IsArabic));
            }

            var totalWidth = shaped.Sum(s => s.Width);
            float x = centerX - totalWidth / 2f;

            var isRtlParagraph = shaped.Any(s => s.IsArabic);

            foreach (var s in isRtlParagraph ? shaped.AsEnumerable().Reverse() : shaped.AsEnumerable())
            {
                DrawShapedRun(canvas, s.Glyphs, x, baselineY, certFont.Font, paint);
                x += s.Width;
            }
        }

        private static (string Seg, bool IsArabic)[] SplitBidiRuns(string text)
        {
            var result = new List<(string, bool)>();
            var current = new System.Text.StringBuilder();
            bool? currentArabic = null;

            foreach (var c in text)
            {
                var isArabic = IsArabicChar(c);
                if (currentArabic.HasValue && currentArabic.Value != isArabic)
                {
                    result.Add((current.ToString(), currentArabic.Value));
                    current.Clear();
                }
                current.Append(c);
                currentArabic = isArabic;
            }

            if (current.Length > 0)
                result.Add((current.ToString(), currentArabic ?? false));

            return result.ToArray();
        }

        private static bool IsArabicChar(char c)
        {
            return (c >= 0x0600 && c <= 0x06FF) ||
                   (c >= 0x0750 && c <= 0x077F) ||
                   (c >= 0x08A0 && c <= 0x08FF) ||
                   (c >= 0xFB50 && c <= 0xFDFF) ||
                   (c >= 0xFE70 && c <= 0xFEFF);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<(HarfBuzzSharp.Blob Blob, HarfBuzzSharp.Face Face)>> HbFaceCache =
            new();

        private static (string Seg, bool IsArabic, List<(ushort Glyph, SKPoint Pos, float Advance)> Glyphs, float Width)
            ShapeRun(string text, CertFont certFont, float letterSpacing, bool isArabic)
        {
            var glyphs = new List<(ushort, SKPoint, float)>();
            float x = 0;

            if (!string.IsNullOrEmpty(certFont.FilePath) && File.Exists(certFont.FilePath))
            {
                var shaped = TryShapeWithHarfBuzz(text, certFont, letterSpacing);
                if (shaped != null)
                    return (text, isArabic, shaped.Value.Glyphs, shaped.Value.Width);
            }

            // Simple shaping fallback (validated fallback fonts or system fonts)
            var glyphIds = certFont.Font.GetGlyphs(text);
            var widths = certFont.Font.GetGlyphWidths(glyphIds);
            for (int i = 0; i < glyphIds.Length; i++)
            {
                glyphs.Add((glyphIds[i], new SKPoint(x, 0), widths[i]));
                x += widths[i];
                if (i < glyphIds.Length - 1)
                    x += letterSpacing;
            }

            return (text, isArabic, glyphs, x);
        }

        /// <summary>
        /// Shapes a run with HarfBuzz. Returns null when the font file is broken and produced no usable
        /// glyphs, so the caller falls back to the simple shaping path.
        /// </summary>
        private static (List<(ushort Glyph, SKPoint Pos, float Advance)> Glyphs, float Width)? TryShapeWithHarfBuzz(
            string text, CertFont certFont, float letterSpacing)
        {
            try
            {
                var faceEntry = HbFaceCache.GetOrAdd(certFont.FilePath, p =>
                    new Lazy<(HarfBuzzSharp.Blob, HarfBuzzSharp.Face)>(() =>
                    {
                        var blob = HarfBuzzSharp.Blob.FromFile(p);
                        return (blob, new HarfBuzzSharp.Face(blob, 0));
                    })).Value;

                using var buffer = new HarfBuzzSharp.Buffer();
                buffer.AddUtf8(text);
                buffer.GuessSegmentProperties();

                using var hbFont = new HarfBuzzSharp.Font(faceEntry.Face);
                hbFont.SetScale((int)(certFont.Font.Size * 64), (int)(certFont.Font.Size * 64));
                hbFont.Shape(buffer);

                var infos = buffer.GlyphInfos;
                var positions = buffer.GlyphPositions;

                if (infos.Length == 0 ||
                    (text.Any(c => !char.IsWhiteSpace(c)) && infos.All(i => i.Codepoint == 0)))
                    return null;

                var glyphs = new List<(ushort, SKPoint, float)>();
                float x = 0;
                for (int i = 0; i < infos.Length; i++)
                {
                    var advancePx = positions[i].XAdvance / 64f;
                    glyphs.Add(((ushort)infos[i].Codepoint,
                        new SKPoint(x + positions[i].XOffset / 64f, positions[i].YOffset / 64f),
                        advancePx));
                    x += advancePx;
                    if (i < infos.Length - 1)
                        x += letterSpacing;
                }

                return (glyphs, x);
            }
            catch
            {
                return null;
            }
        }

        private static void DrawShapedRun(SKCanvas canvas, List<(ushort Glyph, SKPoint Pos, float Advance)> glyphs,
            float startX, float baselineY, SKFont font, SKPaint paint)
        {
            using var builder = new SKTextBlobBuilder();
            var run = builder.AllocatePositionedRun(font, glyphs.Count);

            var glyphIds = new ushort[glyphs.Count];
            var positions = new SKPoint[glyphs.Count];
            for (int i = 0; i < glyphs.Count; i++)
            {
                glyphIds[i] = glyphs[i].Glyph;
                positions[i] = glyphs[i].Pos;
            }
            run.SetGlyphs(glyphIds);
            run.SetPositions(positions);

            using var blob = builder.Build();
            canvas.DrawText(blob, startX, baselineY, paint);
        }

        private static int FitNameFont(string name)
        {
            var len = name?.Length ?? 0;
            if (len <= 24) return 46;
            if (len <= 32) return 38;
            return 32;
        }

        private static int FitCourseFont(string title)
        {
            var len = title?.Length ?? 0;
            if (len <= 45) return 28;
            if (len <= 60) return 24;
            return 20;
        }
    }
}