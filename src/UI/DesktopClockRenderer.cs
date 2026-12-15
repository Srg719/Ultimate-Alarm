using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using UltimateAlarm.Core;

namespace UltimateAlarm.UI
{
    internal static class DesktopClockRenderer
    {
        public static Bitmap RenderWidgetBitmap(
            DesktopWidgetConfig cfg,
            DateTime now,
            WeatherSnapshot weather,
            string nextAlarmText,
            bool isRinging,
            string ringingLabel,
            bool showHoverCue,
            bool includeHitTestCushion,
            float previewScaleOverride)
        {
            DesktopWidgetConfig safeCfg = cfg != null ? cfg.Clone() : new DesktopWidgetConfig();
            safeCfg.Sanitize();

            float s = previewScaleOverride > 0f ? previewScaleOverride : (safeCfg.ScalePercent / 100f);
            if (s < 0.35f) s = 0.35f;
            if (s > 2.2f) s = 2.2f;

            string hourStr = safeCfg.Use24Hour
                ? now.ToString("HH", CultureInfo.InvariantCulture)
                : now.ToString("%h", CultureInfo.InvariantCulture);
            string minStr = now.ToString("mm", CultureInfo.InvariantCulture);
            string secStr = safeCfg.ShowSeconds ? (":" + now.ToString("ss", CultureInfo.InvariantCulture)) : "";
            string amPmStr = safeCfg.Use24Hour ? "" : now.ToString("tt", CultureInfo.InvariantCulture).ToUpperInvariant();

            string dateStr = safeCfg.ShowDate ? now.ToString("ddd, MMM d", CultureInfo.InvariantCulture) : "";
            bool hasWeather = safeCfg.ShowWeather && weather != null && weather.HasData;
            string tempStr = hasWeather ? weather.FormatTemperature(safeCfg.TempUnit) : "";

            bool showThirdLine = isRinging || (safeCfg.ShowNextAlarm && !string.IsNullOrEmpty(nextAlarmText));
            string thirdText = isRinging
                ? ("RINGING  \u00B7  " + (string.IsNullOrEmpty(ringingLabel) ? "Alarm" : ringingLabel))
                : (nextAlarmText ?? "");

            Color mainColor;
            Color subColor;
            ResolvePalette(safeCfg.ColorMode, out mainColor, out subColor);

            using (FontFamily heroFamily = ResolveFontFamily(safeCfg.FontStyle))
            using (FontFamily subFamily = ResolveSubFontFamily(safeCfg.FontStyle))
            using (StringFormat typoFmt = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                typoFmt.FormatFlags |= StringFormatFlags.NoWrap;

                int heroStyle = GetFontStyle(safeCfg.FontStyle);
                float heroEm = 78f * s;
                float secEm = 27f * s;
                float amPmEm = 15f * s;
                float subEm = 15.2f * s;
                float thirdEm = 11.8f * s;

                using (GraphicsPath hrPath = new GraphicsPath())
                using (GraphicsPath minPath = new GraphicsPath())
                using (GraphicsPath secPath = new GraphicsPath())
                using (GraphicsPath amPmPath = new GraphicsPath())
                using (GraphicsPath datePath = new GraphicsPath())
                using (GraphicsPath tempPath = new GraphicsPath())
                using (GraphicsPath thirdPath = new GraphicsPath())
                {
                    hrPath.AddString(hourStr, heroFamily, heroStyle, heroEm, new PointF(0f, 0f), typoFmt);
                    minPath.AddString(minStr, heroFamily, heroStyle, heroEm, new PointF(0f, 0f), typoFmt);

                    RectangleF hrBounds = GetSafeBounds(hrPath, heroEm * 0.55f, heroEm * 0.72f);
                    RectangleF minBounds = GetSafeBounds(minPath, heroEm * 0.55f, heroEm * 0.72f);

                    RectangleF secBounds = RectangleF.Empty;
                    if (!string.IsNullOrEmpty(secStr))
                    {
                        secPath.AddString(secStr, heroFamily, heroStyle, secEm, new PointF(0f, 0f), typoFmt);
                        secBounds = GetSafeBounds(secPath, secEm * 0.8f, secEm * 0.72f);
                    }

                    RectangleF amPmBounds = RectangleF.Empty;
                    if (!string.IsNullOrEmpty(amPmStr))
                    {
                        amPmPath.AddString(amPmStr, subFamily, (int)FontStyle.Bold, amPmEm, new PointF(0f, 0f), typoFmt);
                        amPmBounds = GetSafeBounds(amPmPath, amPmEm * 1.4f, amPmEm * 0.75f);
                    }

                    float colonDiameter = Math.Max(4.2f, 7.2f * s);
                    float colonGap = 11.5f * s;
                    float colonBlockW = colonDiameter + colonGap * 2f;

                    float heroContentW = hrBounds.Width + colonBlockW + minBounds.Width;
                    if (!secBounds.IsEmpty)
                    {
                        heroContentW += 6.5f * s + secBounds.Width;
                    }
                    if (!amPmBounds.IsEmpty)
                    {
                        heroContentW += 8.0f * s + amPmBounds.Width;
                    }

                    float inkTop = Math.Min(hrBounds.Top, minBounds.Top);
                    float inkBottom = Math.Max(hrBounds.Bottom, minBounds.Bottom);
                    float inkHeight = Math.Max(20f * s, inkBottom - inkTop);

                    // Measure Sub-line (date + weather icon + temperature)
                    RectangleF dateBounds = RectangleF.Empty;
                    RectangleF tempBounds = RectangleF.Empty;
                    float iconSize = hasWeather ? (18.5f * s) : 0f;
                    float subGapDateToIcon = (!string.IsNullOrEmpty(dateStr) && hasWeather) ? (9.5f * s) : 0f;
                    float subGapIconToTemp = hasWeather ? (6.5f * s) : 0f;

                    if (!string.IsNullOrEmpty(dateStr))
                    {
                        datePath.AddString(dateStr, subFamily, (int)FontStyle.Regular, subEm, new PointF(0f, 0f), typoFmt);
                        dateBounds = GetSafeBounds(datePath, subEm * 4.5f, subEm * 0.78f);
                    }
                    if (hasWeather && !string.IsNullOrEmpty(tempStr))
                    {
                        tempPath.AddString(tempStr, subFamily, (int)FontStyle.Regular, subEm, new PointF(0f, 0f), typoFmt);
                        tempBounds = GetSafeBounds(tempPath, subEm * 2.5f, subEm * 0.78f);
                    }

                    float subRowW = dateBounds.Width + subGapDateToIcon + iconSize + subGapIconToTemp + tempBounds.Width;
                    float subRowH = Math.Max(iconSize, Math.Max(dateBounds.Height, tempBounds.Height));
                    bool hasSubRow = !string.IsNullOrEmpty(dateStr) || hasWeather;

                    // Measure Third micro-line (Next Alarm or Ringing badge)
                    RectangleF thirdBounds = RectangleF.Empty;
                    float thirdIconSize = showThirdLine ? (12.0f * s) : 0f;
                    float thirdGap = showThirdLine ? (5.5f * s) : 0f;
                    if (showThirdLine)
                    {
                        thirdPath.AddString(thirdText, subFamily, (int)(isRinging ? FontStyle.Bold : FontStyle.Regular), thirdEm, new PointF(0f, 0f), typoFmt);
                        thirdBounds = GetSafeBounds(thirdPath, thirdEm * 5f, thirdEm * 0.78f);
                    }
                    float thirdRowW = showThirdLine ? (thirdIconSize + thirdGap + thirdBounds.Width + (isRinging ? 18f * s : 0f)) : 0f;
                    float thirdRowH = showThirdLine ? Math.Max(thirdIconSize, thirdBounds.Height) + (isRinging ? 8f * s : 0f) : 0f;

                    // Total layout dimensions
                    bool isFrosted = string.Equals(safeCfg.Style, "Frosted", StringComparison.OrdinalIgnoreCase);
                    bool isGlow = string.Equals(safeCfg.Style, "Glow", StringComparison.OrdinalIgnoreCase);
                    float padX = (isFrosted || showHoverCue ? 26f : (isGlow ? 30f : 20f)) * s;
                    float padTop = (isFrosted || showHoverCue ? 18f : (isGlow ? 22f : 14f)) * s;
                    float padBottom = (isFrosted || showHoverCue ? 18f : (isGlow ? 22f : 14f)) * s;
                    float gapHeroToSub = hasSubRow ? (10.5f * s) : 0f;
                    float gapSubToThird = showThirdLine ? (hasSubRow ? 8.5f * s : 10.5f * s) : 0f;

                    float maxContentW = Math.Max(heroContentW, Math.Max(subRowW, thirdRowW));
                    int bmpW = Math.Max(64, (int)Math.Ceiling(maxContentW + padX * 2f));
                    float totalContentH = inkHeight + gapHeroToSub + subRowH + gapSubToThird + thirdRowH;
                    int bmpH = Math.Max(48, (int)Math.Ceiling(totalContentH + padTop + padBottom));

                    Bitmap bmp = new Bitmap(bmpW, bmpH, PixelFormat.Format32bppPArgb);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        g.Clear(Color.Transparent);

                        RectangleF backdropRect = new RectangleF(1.5f, 1.5f, bmpW - 3f, bmpH - 3f);
                        float cornerR = Math.Min(22f * s, Math.Min(backdropRect.Width, backdropRect.Height) * 0.45f);

                        if (includeHitTestCushion && !isFrosted)
                        {
                            using (GraphicsPath hitPath = CreateRoundRectF(backdropRect, cornerR))
                            using (SolidBrush hitBr = new SolidBrush(Color.FromArgb(1, 0, 0, 0)))
                            {
                                g.FillPath(hitBr, hitPath);
                            }
                        }

                        if (isGlow)
                        {
                            Color glowCol = UiTheme.AccentPrimary;
                            using (GraphicsPath glowEllipse = new GraphicsPath())
                            {
                                glowEllipse.AddEllipse(4f, 4f, bmpW - 8f, bmpH - 8f);
                                using (PathGradientBrush pgb = new PathGradientBrush(glowEllipse))
                                {
                                    pgb.CenterPoint = new PointF(bmpW * 0.5f, bmpH * 0.48f);
                                    pgb.CenterColor = Color.FromArgb(72, glowCol.R, glowCol.G, glowCol.B);
                                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, glowCol.R, glowCol.G, glowCol.B) };
                                    g.FillPath(pgb, glowEllipse);
                                }
                            }
                        }

                        if (isFrosted)
                        {
                            using (GraphicsPath bgPath = CreateRoundRectF(backdropRect, cornerR))
                            {
                                using (LinearGradientBrush bgBr = new LinearGradientBrush(
                                    backdropRect,
                                    Color.FromArgb(148, 16, 22, 38),
                                    Color.FromArgb(128, 9, 13, 24),
                                    LinearGradientMode.Vertical))
                                {
                                    g.FillPath(bgBr, bgPath);
                                }
                                using (Pen rimPen = new Pen(Color.FromArgb(46, 255, 255, 255), Math.Max(1f, 1.1f * s)))
                                {
                                    g.DrawPath(rimPen, bgPath);
                                }
                            }
                        }

                        if (showHoverCue)
                        {
                            using (GraphicsPath cuePath = CreateRoundRectF(backdropRect, cornerR))
                            {
                                if (!isFrosted)
                                {
                                    using (SolidBrush cueFill = new SolidBrush(Color.FromArgb(24, 255, 255, 255)))
                                    {
                                        g.FillPath(cueFill, cuePath);
                                    }
                                }
                                using (Pen cuePen = new Pen(Color.FromArgb(88, 255, 255, 255), 1.2f))
                                {
                                    g.DrawPath(cuePen, cuePath);
                                }
                            }
                        }

                        // 1. Draw Hero Time Row
                        float heroStartX = (bmpW - heroContentW) * 0.5f;
                        float cursorX = heroStartX;
                        float heroBaseShiftY = padTop - inkTop;

                        // Hour digits
                        DrawPathWithSoftShadow(g, hrPath, cursorX - hrBounds.Left, heroBaseShiftY, mainColor, s, true);
                        cursorX += hrBounds.Width;

                        // Minimal circular colon dots
                        float dotX = cursorX + colonGap;
                        float topDotY = padTop + inkHeight * 0.34f - colonDiameter * 0.5f;
                        float botDotY = padTop + inkHeight * 0.68f - colonDiameter * 0.5f;
                        DrawDotWithShadow(g, dotX, topDotY, colonDiameter, mainColor, s);
                        DrawDotWithShadow(g, dotX, botDotY, colonDiameter, mainColor, s);
                        cursorX += colonBlockW;

                        // Minute digits
                        DrawPathWithSoftShadow(g, minPath, cursorX - minBounds.Left, heroBaseShiftY, mainColor, s, true);
                        cursorX += minBounds.Width;

                        // Optional Seconds
                        if (!secBounds.IsEmpty)
                        {
                            cursorX += 6.5f * s;
                            float secOffsetY = (padTop + inkHeight) - secBounds.Bottom;
                            DrawPathWithSoftShadow(g, secPath, cursorX - secBounds.Left, secOffsetY, Color.FromArgb(228, subColor.R, subColor.G, subColor.B), s, false);
                            cursorX += secBounds.Width;
                        }

                        // Optional AM/PM
                        if (!amPmBounds.IsEmpty)
                        {
                            cursorX += 8.0f * s;
                            float amPmOffsetY = padTop + inkHeight * 0.24f - amPmBounds.Top;
                            DrawPathWithSoftShadow(g, amPmPath, cursorX - amPmBounds.Left, amPmOffsetY, Color.FromArgb(225, subColor.R, subColor.G, subColor.B), s, false);
                        }

                        // 2. Draw Sub-Line (Date + Weather Icon + Temp)
                        float nextY = padTop + inkHeight + gapHeroToSub;
                        if (hasSubRow)
                        {
                            float subX = (bmpW - subRowW) * 0.5f;
                            float subCenterY = nextY + subRowH * 0.5f;

                            if (!string.IsNullOrEmpty(dateStr))
                            {
                                float dateShiftX = subX - dateBounds.Left;
                                float dateShiftY = subCenterY - (dateBounds.Top + dateBounds.Height * 0.5f);
                                DrawPathWithSoftShadow(g, datePath, dateShiftX, dateShiftY, subColor, s, false);
                                subX += dateBounds.Width + subGapDateToIcon;
                            }

                            if (hasWeather)
                            {
                                RectangleF iconRect = new RectangleF(subX, subCenterY - iconSize * 0.5f, iconSize, iconSize);
                                DrawWeatherIcon(g, iconRect, weather.WeatherCode, weather.IsDay);
                                subX += iconSize + subGapIconToTemp;

                                if (!string.IsNullOrEmpty(tempStr))
                                {
                                    float tempShiftX = subX - tempBounds.Left;
                                    float tempShiftY = subCenterY - (tempBounds.Top + tempBounds.Height * 0.5f);
                                    DrawPathWithSoftShadow(g, tempPath, tempShiftX, tempShiftY, subColor, s, false);
                                }
                            }

                            nextY += subRowH + gapSubToThird;
                        }
                        else if (showThirdLine)
                        {
                            nextY += gapSubToThird;
                        }

                        // 3. Draw Optional Third Micro-Line (Next Alarm / Active Ring)
                        if (showThirdLine)
                        {
                            float thirdStartX = (bmpW - thirdRowW) * 0.5f;
                            if (isRinging)
                            {
                                RectangleF pillRect = new RectangleF(thirdStartX, nextY, thirdRowW, thirdRowH);
                                using (GraphicsPath pillPath = CreateRoundRectF(pillRect, thirdRowH * 0.5f))
                                using (SolidBrush pillBr = new SolidBrush(Color.FromArgb(215, UiTheme.DangerRed.R, UiTheme.DangerRed.G, UiTheme.DangerRed.B)))
                                {
                                    g.FillPath(pillBr, pillPath);
                                }
                                thirdStartX += 9f * s;
                            }

                            float thirdCenterY = nextY + thirdRowH * 0.5f;
                            Color alarmTint = isRinging
                                ? Color.White
                                : Color.FromArgb(210, subColor.R, subColor.G, subColor.B);

                            Rectangle bellRect = new Rectangle(
                                (int)Math.Round(thirdStartX),
                                (int)Math.Round(thirdCenterY - thirdIconSize * 0.5f),
                                Math.Max(8, (int)Math.Round(thirdIconSize)),
                                Math.Max(8, (int)Math.Round(thirdIconSize)));

                            if (!isRinging)
                            {
                                Rectangle shadowBell = new Rectangle(bellRect.X + 1, bellRect.Y + 1, bellRect.Width, bellRect.Height);
                                UiIcons.DrawGlyph(g, UiGlyph.Alarm, shadowBell, Color.FromArgb(95, 0, 0, 0), Math.Max(1.1f, 1.35f * s));
                            }
                            UiIcons.DrawGlyph(g, UiGlyph.Alarm, bellRect, alarmTint, Math.Max(1.1f, 1.35f * s));

                            float textX = thirdStartX + thirdIconSize + thirdGap - thirdBounds.Left;
                            float textY = thirdCenterY - (thirdBounds.Top + thirdBounds.Height * 0.5f);
                            DrawPathWithSoftShadow(g, thirdPath, textX, textY, alarmTint, s, false);
                        }
                    }

                    return bmp;
                }
            }
        }

        private static void DrawPathWithSoftShadow(Graphics g, GraphicsPath srcPath, float dx, float dy, Color fill, float scale, bool strongShadow)
        {
            if (srcPath == null || srcPath.PointCount == 0) return;

            using (GraphicsPath p = (GraphicsPath)srcPath.Clone())
            using (Matrix m = new Matrix())
            {
                m.Translate(dx, dy);
                p.Transform(m);

                float off1 = Math.Max(1.0f, 1.8f * scale);
                float off2 = Math.Max(1.5f, 3.0f * scale);

                if (strongShadow)
                {
                    DrawTranslatedShadow(g, p, off2 * 0.65f, off2, Color.FromArgb(30, 0, 0, 0));
                    DrawTranslatedShadow(g, p, off1 * 0.55f, off1, Color.FromArgb(52, 0, 0, 0));
                    DrawTranslatedShadow(g, p, 0.7f * scale, 1.1f * scale, Color.FromArgb(72, 0, 0, 0));
                }
                else
                {
                    DrawTranslatedShadow(g, p, 0.7f * scale, 1.3f * scale, Color.FromArgb(78, 0, 0, 0));
                }

                using (SolidBrush br = new SolidBrush(fill))
                {
                    g.FillPath(br, p);
                }
            }
        }

        private static void DrawTranslatedShadow(Graphics g, GraphicsPath path, float sx, float sy, Color shadowColor)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(sx, sy);
            using (SolidBrush br = new SolidBrush(shadowColor))
            {
                g.FillPath(br, path);
            }
            g.Restore(st);
        }

        private static void DrawDotWithShadow(Graphics g, float x, float y, float diameter, Color color, float scale)
        {
            float off = Math.Max(1.0f, 1.6f * scale);
            using (SolidBrush sh1 = new SolidBrush(Color.FromArgb(36, 0, 0, 0)))
            using (SolidBrush sh2 = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            using (SolidBrush br = new SolidBrush(color))
            {
                g.FillEllipse(sh1, x + off * 0.7f, y + off * 1.4f, diameter, diameter);
                g.FillEllipse(sh2, x + 0.6f * scale, y + 1.0f * scale, diameter, diameter);
                g.FillEllipse(br, x, y, diameter, diameter);
            }
        }

        private static void DrawWeatherIcon(Graphics g, RectangleF rect, int wmoCode, bool isDay)
        {
            float x = rect.X;
            float y = rect.Y;
            float w = rect.Width;
            float h = rect.Height;
            float u = Math.Min(w, h);

            // Clear sky
            if (wmoCode == 0)
            {
                if (isDay)
                {
                    DrawSun(g, x + w * 0.5f, y + h * 0.5f, u * 0.25f, u * 0.43f);
                }
                else
                {
                    DrawCrescentMoon(g, x + w * 0.5f, y + h * 0.5f, u * 0.34f);
                }
                return;
            }

            // Partly cloudy (1-2)
            if (wmoCode == 1 || wmoCode == 2)
            {
                if (isDay)
                {
                    DrawSun(g, x + w * 0.36f, y + h * 0.36f, u * 0.17f, u * 0.29f);
                }
                else
                {
                    DrawCrescentMoon(g, x + w * 0.36f, y + h * 0.34f, u * 0.22f);
                }
                DrawCloud(g, new RectangleF(x + w * 0.18f, y + h * 0.34f, w * 0.74f, h * 0.50f), Color.FromArgb(245, 250, 255));
                return;
            }

            // Overcast (3)
            if (wmoCode == 3)
            {
                DrawCloud(g, new RectangleF(x + w * 0.20f, y + h * 0.16f, w * 0.66f, h * 0.45f), Color.FromArgb(205, 222, 240));
                DrawCloud(g, new RectangleF(x + w * 0.08f, y + h * 0.30f, w * 0.76f, h * 0.52f), Color.FromArgb(244, 249, 255));
                return;
            }

            // Fog (45, 48)
            if (wmoCode == 45 || wmoCode == 48)
            {
                DrawCloud(g, new RectangleF(x + w * 0.14f, y + h * 0.14f, w * 0.72f, h * 0.46f), Color.FromArgb(228, 238, 250));
                using (Pen mistPen = new Pen(Color.FromArgb(215, 200, 222, 248), Math.Max(1.3f, u * 0.09f)))
                {
                    mistPen.StartCap = LineCap.Round;
                    mistPen.EndCap = LineCap.Round;
                    g.DrawLine(mistPen, x + w * 0.18f, y + h * 0.72f, x + w * 0.82f, y + h * 0.72f);
                    g.DrawLine(mistPen, x + w * 0.26f, y + h * 0.88f, x + w * 0.74f, y + h * 0.88f);
                }
                return;
            }

            // Snow (71-77, 85-86)
            if ((wmoCode >= 71 && wmoCode <= 77) || wmoCode == 85 || wmoCode == 86)
            {
                DrawCloud(g, new RectangleF(x + w * 0.10f, y + h * 0.10f, w * 0.80f, h * 0.52f), Color.FromArgb(245, 250, 255));
                float dotR = Math.Max(1.2f, u * 0.075f);
                using (SolidBrush snowBr = new SolidBrush(Color.FromArgb(255, 178, 235, 255)))
                {
                    g.FillEllipse(snowBr, x + w * 0.26f - dotR, y + h * 0.73f - dotR, dotR * 2f, dotR * 2f);
                    g.FillEllipse(snowBr, x + w * 0.50f - dotR, y + h * 0.82f - dotR, dotR * 2f, dotR * 2f);
                    g.FillEllipse(snowBr, x + w * 0.72f - dotR, y + h * 0.73f - dotR, dotR * 2f, dotR * 2f);
                }
                return;
            }

            // Thunderstorm (95-99) — crisp white cloud + golden lightning bolt + blue raindrop
            if (wmoCode >= 95 && wmoCode <= 99)
            {
                DrawCloud(g, new RectangleF(x + w * 0.08f, y + h * 0.08f, w * 0.84f, h * 0.52f), Color.FromArgb(245, 250, 255));

                PointF[] bolt = new PointF[]
                {
                    new PointF(x + w * 0.44f, y + h * 0.52f),
                    new PointF(x + w * 0.30f, y + h * 0.73f),
                    new PointF(x + w * 0.42f, y + h * 0.73f),
                    new PointF(x + w * 0.34f, y + h * 0.96f),
                    new PointF(x + w * 0.54f, y + h * 0.67f),
                    new PointF(x + w * 0.42f, y + h * 0.67f)
                };
                using (SolidBrush boltBr = new SolidBrush(Color.FromArgb(255, 255, 214, 10)))
                {
                    g.FillPolygon(boltBr, bolt);
                }

                using (Pen dropPen = new Pen(Color.FromArgb(255, 79, 195, 247), Math.Max(1.4f, u * 0.11f)))
                {
                    dropPen.StartCap = LineCap.Round;
                    dropPen.EndCap = LineCap.Round;
                    g.DrawLine(dropPen, x + w * 0.70f, y + h * 0.65f, x + w * 0.64f, y + h * 0.86f);
                }
                return;
            }

            // Drizzle / Rain / Showers (51-67, 80-82, fallback)
            DrawCloud(g, new RectangleF(x + w * 0.10f, y + h * 0.10f, w * 0.80f, h * 0.52f), Color.FromArgb(245, 250, 255));
            using (Pen rainPen = new Pen(Color.FromArgb(255, 79, 195, 247), Math.Max(1.3f, u * 0.10f)))
            {
                rainPen.StartCap = LineCap.Round;
                rainPen.EndCap = LineCap.Round;
                g.DrawLine(rainPen, x + w * 0.32f, y + h * 0.68f, x + w * 0.25f, y + h * 0.89f);
                g.DrawLine(rainPen, x + w * 0.53f, y + h * 0.68f, x + w * 0.46f, y + h * 0.92f);
                g.DrawLine(rainPen, x + w * 0.73f, y + h * 0.68f, x + w * 0.66f, y + h * 0.88f);
            }
        }

        private static void DrawSun(Graphics g, float cx, float cy, float coreR, float rayOuterR)
        {
            float rayInnerR = coreR * 1.25f;
            using (Pen rayPen = new Pen(Color.FromArgb(255, 255, 213, 79), Math.Max(1.2f, coreR * 0.28f)))
            {
                rayPen.StartCap = LineCap.Round;
                rayPen.EndCap = LineCap.Round;
                for (int i = 0; i < 8; i++)
                {
                    double ang = i * (Math.PI / 4.0);
                    g.DrawLine(
                        rayPen,
                        cx + (float)(Math.Cos(ang) * rayInnerR),
                        cy + (float)(Math.Sin(ang) * rayInnerR),
                        cx + (float)(Math.Cos(ang) * rayOuterR),
                        cy + (float)(Math.Sin(ang) * rayOuterR));
                }
            }
            using (SolidBrush sunBr = new SolidBrush(Color.FromArgb(255, 255, 213, 79)))
            {
                g.FillEllipse(sunBr, cx - coreR, cy - coreR, coreR * 2f, coreR * 2f);
            }
        }

        private static void DrawCrescentMoon(Graphics g, float cx, float cy, float r)
        {
            using (GraphicsPath moonPath = new GraphicsPath(FillMode.Alternate))
            {
                moonPath.AddEllipse(cx - r, cy - r, r * 2f, r * 2f);
                moonPath.AddEllipse(cx - r * 0.35f, cy - r * 1.15f, r * 1.75f, r * 1.75f);
                using (SolidBrush br = new SolidBrush(Color.FromArgb(255, 232, 240, 255)))
                {
                    g.FillPath(br, moonPath);
                }
            }
        }

        private static void DrawCloud(Graphics g, RectangleF box, Color fillColor)
        {
            float x = box.X;
            float y = box.Y;
            float w = box.Width;
            float h = box.Height;

            using (GraphicsPath shadow = BuildCloudPath(x + 0.8f, y + 1.1f, w, h))
            using (SolidBrush shBr = new SolidBrush(Color.FromArgb(72, 0, 0, 0)))
            {
                g.FillPath(shBr, shadow);
            }

            using (GraphicsPath cloud = BuildCloudPath(x, y, w, h))
            using (SolidBrush br = new SolidBrush(fillColor))
            {
                g.FillPath(br, cloud);
            }
        }

        private static GraphicsPath BuildCloudPath(float x, float y, float w, float h)
        {
            GraphicsPath gp = new GraphicsPath(FillMode.Winding);
            gp.AddEllipse(x, y + h * 0.34f, w * 0.44f, h * 0.66f);
            gp.AddEllipse(x + w * 0.22f, y, w * 0.50f, h * 0.82f);
            gp.AddEllipse(x + w * 0.52f, y + h * 0.26f, w * 0.48f, h * 0.74f);
            gp.AddRectangle(new RectangleF(x + w * 0.20f, y + h * 0.48f, w * 0.60f, h * 0.52f));
            return gp;
        }

        private static void ResolvePalette(string colorMode, out Color mainColor, out Color subColor)
        {
            if (string.Equals(colorMode, "Warm", StringComparison.OrdinalIgnoreCase))
            {
                mainColor = Color.FromArgb(255, 246, 232);
                subColor = Color.FromArgb(255, 230, 199);
                return;
            }
            if (string.Equals(colorMode, "Ice", StringComparison.OrdinalIgnoreCase))
            {
                mainColor = Color.FromArgb(234, 246, 255);
                subColor = Color.FromArgb(198, 228, 255);
                return;
            }
            if (string.Equals(colorMode, "Accent", StringComparison.OrdinalIgnoreCase))
            {
                Color acc = UiTheme.AccentPrimary;
                int r = Math.Min(255, (int)Math.Round(acc.R * 0.58 + 255 * 0.42));
                int gr = Math.Min(255, (int)Math.Round(acc.G * 0.58 + 255 * 0.42));
                int b = Math.Min(255, (int)Math.Round(acc.B * 0.58 + 255 * 0.42));
                mainColor = Color.FromArgb(r, gr, b);
                subColor = Color.FromArgb(236, 244, 255);
                return;
            }
            mainColor = Color.White;
            subColor = Color.FromArgb(242, 246, 255);
        }

        private static FontFamily ResolveFontFamily(string fontStyle)
        {
            string[] candidates;
            if (string.Equals(fontStyle, "Clean", StringComparison.OrdinalIgnoreCase))
            {
                candidates = new string[] { "Segoe UI Semilight", "Segoe UI", "Arial" };
            }
            else if (string.Equals(fontStyle, "Geometric", StringComparison.OrdinalIgnoreCase))
            {
                candidates = new string[] { "Century Gothic", "Bahnschrift", "Segoe UI", "Arial" };
            }
            else if (string.Equals(fontStyle, "Mono", StringComparison.OrdinalIgnoreCase))
            {
                candidates = new string[] { "Consolas", "Cascadia Mono", "Segoe UI", "Arial" };
            }
            else
            {
                candidates = new string[] { "Segoe UI Light", "Segoe UI Semilight", "Segoe UI", "Arial" };
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                try
                {
                    return new FontFamily(candidates[i]);
                }
                catch { }
            }
            return new FontFamily(GenericFontFamilies.SansSerif);
        }

        private static FontFamily ResolveSubFontFamily(string fontStyle)
        {
            if (string.Equals(fontStyle, "Mono", StringComparison.OrdinalIgnoreCase))
            {
                try { return new FontFamily("Consolas"); } catch { }
            }
            string[] candidates = new string[] { "Segoe UI", "Arial" };
            for (int i = 0; i < candidates.Length; i++)
            {
                try { return new FontFamily(candidates[i]); } catch { }
            }
            return new FontFamily(GenericFontFamilies.SansSerif);
        }

        private static int GetFontStyle(string fontStyle)
        {
            if (string.Equals(fontStyle, "Mono", StringComparison.OrdinalIgnoreCase))
            {
                return (int)FontStyle.Regular;
            }
            return (int)FontStyle.Regular;
        }

        private static RectangleF GetSafeBounds(GraphicsPath path, float fallbackW, float fallbackH)
        {
            if (path == null || path.PointCount == 0)
            {
                return new RectangleF(0f, 0f, fallbackW, fallbackH);
            }
            RectangleF b = path.GetBounds();
            if (b.Width <= 0f || b.Height <= 0f)
            {
                return new RectangleF(0f, 0f, fallbackW, fallbackH);
            }
            return b;
        }

        private static GraphicsPath CreateRoundRectF(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (rect.Width <= 0f || rect.Height <= 0f)
            {
                path.AddRectangle(rect);
                return path;
            }
            float r = Math.Max(1f, Math.Min(radius, Math.Min(rect.Width, rect.Height) * 0.5f));
            float d = r * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }
}
