using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskPet.Animation;

/// <summary>
/// Procedurally render cat-expression sprites as PNG sequences.
/// Each state has 2–4 frames with slight variations (blink, ear twitch, tail flick).
/// Replace these with real artwork (e.g. 罗小黑 sprite sheets) by dropping
/// PNG sequences into assets/sprites/ and setting UseGeneratedSprites = false.
/// </summary>
public static class CatSpriteGenerator
{
    public static bool UseGeneratedSprites { get; set; } = true;

    private const int W = 120, H = 120;
    private static readonly Color BgTransparent = Color.FromArgb(0, 0, 0, 0);
    private static readonly Color CatOrange = Color.FromRgb(255, 180, 100);
    private static readonly Color CatDark = Color.FromRgb(80, 50, 20);
    private static readonly Color White = Color.FromRgb(255, 255, 255);
    private static readonly Color Pink = Color.FromRgb(255, 150, 170);
    private static readonly Color Black = Color.FromRgb(40, 25, 15);

    public static void GenerateAll(string spritesDir)
    {
        Directory.CreateDirectory(spritesDir);

        // Define states and frame counts
        var states = new Dictionary<string, int>
        {
            ["idle"] = 4,
            ["happy"] = 4,
            ["thinking"] = 3,
            ["talking"] = 4,
            ["sleeping"] = 2,
            ["surprised"] = 3,
            ["love"] = 4,
            ["sit"] = 2,
            ["walk"] = 4,
            ["blink"] = 2,
        };

        foreach (var (state, frameCount) in states)
        {
            var dir = Path.Combine(spritesDir, state);
            Directory.CreateDirectory(dir);
            for (var i = 0; i < frameCount; i++)
            {
                var path = Path.Combine(dir, $"{i}.png");
                if (File.Exists(path)) continue;
                RenderFrame(state, i, path);
            }
        }
    }

    private static void RenderFrame(string state, int index, string path)
    {
        var dv = new DrawingVisual();
        using (var ctx = dv.RenderOpen())
        {
            DrawCat(ctx, state, index);
        }

        var bmp = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);

        using var fs = new FileStream(path, FileMode.Create);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        enc.Save(fs);
    }

    private static void DrawCat(DrawingContext ctx, string state, int frame)
    {
        // ── Body (oval, centered lower) ──
        var bodyY = state == "sit" ? 50 : 55;
        ctx.DrawEllipse(
            new SolidColorBrush(CatOrange), null,
            new Point(60, bodyY + 18), 28, 22);

        // ── Head (circle) ──
        var headY = state == "sleeping" ? 58 : 44;
        var headX = 60;
        if (state == "walk") headX = 60 + (frame % 2 == 0 ? -3 : 3);
        ctx.DrawEllipse(
            new SolidColorBrush(CatOrange), null,
            new Point(headX, headY), 22, 20);

        // ── Ears (triangles) ──
        var earL = state == "sleeping" ? 3 : 0;
        DrawTriangle(ctx, CatOrange, new Point(headX - 17, headY - 5 - earL),
            new Point(headX - 12, headY - 22), new Point(headX - 2, headY - 5));
        DrawTriangle(ctx, CatOrange, new Point(headX + 17, headY - 5 - earL),
            new Point(headX + 12, headY - 22), new Point(headX + 2, headY - 5));
        // Inner ear pink
        DrawTriangle(ctx, Pink, new Point(headX - 15, headY - 7 - earL),
            new Point(headX - 12, headY - 19), new Point(headX - 4, headY - 7));
        DrawTriangle(ctx, Pink, new Point(headX + 15, headY - 7 - earL),
            new Point(headX + 12, headY - 19), new Point(headX + 4, headY - 7));

        // ── Face features ──
        var eyeY = headY - 3;
        var blink = state == "blink" || (state == "idle" && frame == 2);
        bool isSleeping = state == "sleeping";

        if (isSleeping)
        {
            // Closed eyes (arcs)
            DrawArc(ctx, CatDark, headX - 7, eyeY - 3, 5, 1, true);
            DrawArc(ctx, CatDark, headX + 7, eyeY - 3, 5, 1, true);
        }
        else if (blink)
        {
            // Blink — horizontal lines
            ctx.DrawLine(new Pen(new SolidColorBrush(CatDark), 1.5),
                new Point(headX - 10, eyeY), new Point(headX - 3, eyeY));
            ctx.DrawLine(new Pen(new SolidColorBrush(CatDark), 1.5),
                new Point(headX + 10, eyeY), new Point(headX + 3, eyeY));
        }
        else
        {
            DrawEyes(ctx, state, headX, eyeY);
        }

        // ── Mouth ──
        DrawMouth(ctx, state, headX, headY + 7);

        // ── Blush (happy/love) ──
        if (state is "happy" or "love")
        {
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(100, 255, 120, 140)), null,
                new Point(headX - 12, headY + 5), 4, 3);
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(100, 255, 120, 140)), null,
                new Point(headX + 12, headY + 5), 4, 3);
        }

        // ── Sweat drop (thinking) ──
        if (state == "thinking" && frame == 1)
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(180, 100, 180, 255)), null,
                new Point(headX + 20, headY - 12), 4, 6);

        // ── Hearts (love) ──
        if (state == "love" && frame > 0)
            DrawHeart(ctx, headX + (frame % 2 == 0 ? -22 : 22), headY - 20 + frame * 3, 6);

        // ── ZZZ (sleeping) ──
        if (state == "sleeping")
        {
            var zy = headY - 15 + frame * 6;
            DrawText(ctx, "z", headX + 18, (int)(zy), 10 + frame * 2, CatDark);
        }
    }

    private static void DrawEyes(DrawingContext ctx, string state, double cx, double ey)
    {
        switch (state)
        {
            case "happy":
            case "love":
                // ^ ^  happy eyes
                DrawArc(ctx, CatDark, cx - 7, ey - 4, 5, 3, false);
                DrawArc(ctx, CatDark, cx + 7, ey - 4, 5, 3, false);
                break;
            case "thinking":
                // > <  thinking (slightly offset)
                ctx.DrawEllipse(new SolidColorBrush(CatDark), null, new Point(cx - 5, ey), 2.5, 3);
                ctx.DrawEllipse(new SolidColorBrush(CatDark), null, new Point(cx + 7, ey), 2.5, 3);
                break;
            case "surprised":
                // O O  wide eyes
                ctx.DrawEllipse(new SolidColorBrush(White), null, new Point(cx - 6, ey), 5, 5);
                ctx.DrawEllipse(new SolidColorBrush(White), null, new Point(cx + 6, ey), 5, 5);
                ctx.DrawEllipse(new SolidColorBrush(CatDark), null, new Point(cx - 6, ey), 2, 2);
                ctx.DrawEllipse(new SolidColorBrush(CatDark), null, new Point(cx + 6, ey), 2, 2);
                break;
            default: // idle/walk/sit/talking/blink
                // • •  neutral round eyes
                ctx.DrawEllipse(new SolidColorBrush(White), null, new Point(cx - 7, ey), 4.5, 5);
                ctx.DrawEllipse(new SolidColorBrush(White), null, new Point(cx + 7, ey), 4.5, 5);
                ctx.DrawEllipse(new SolidColorBrush(CatDark), null, new Point(cx - 7, ey), 2.2, 2.5);
                ctx.DrawEllipse(new SolidColorBrush(CatDark), null, new Point(cx + 7, ey), 2.2, 2.5);
                break;
        }
    }

    private static void DrawMouth(DrawingContext ctx, string state, double cx, double my)
    {
        switch (state)
        {
            case "happy":
            case "love":
                // w  smile
                DrawArc(ctx, CatDark, cx, my, 5, 3, true);
                break;
            case "surprised":
            case "talking":
                // o  open mouth (talking alternates size)
                var r = state == "surprised" ? 3.5 : 2.5;
                ctx.DrawEllipse(new SolidColorBrush(CatDark), null, new Point(cx, my + 1), r, r);
                break;
            case "thinking":
                // へ  slight curve
                DrawArc(ctx, CatDark, cx + 2, my + 3, 4, 2, true);
                break;
            default: // idle/walk/sit/sleeping/blink
                // へ small curve
                DrawArc(ctx, CatDark, cx, my + 1, 3, 1.5, true);
                break;
        }

        // Whiskers
        var wPen = new Pen(new SolidColorBrush(CatDark), 0.8);
        ctx.DrawLine(wPen, new Point(cx - 22, my - 5), new Point(cx - 12, my - 1));
        ctx.DrawLine(wPen, new Point(cx - 22, my + 1), new Point(cx - 12, my + 1));
        ctx.DrawLine(wPen, new Point(cx + 22, my - 5), new Point(cx + 12, my - 1));
        ctx.DrawLine(wPen, new Point(cx + 22, my + 1), new Point(cx + 12, my + 1));
    }

    private static void DrawTriangle(DrawingContext ctx, Color color, Point p1, Point p2, Point p3)
    {
        var geo = new StreamGeometry();
        using (var gctx = geo.Open())
        {
            gctx.BeginFigure(p1, true, true);
            gctx.LineTo(p2, true, true);
            gctx.LineTo(p3, true, true);
        }
        ctx.DrawGeometry(new SolidColorBrush(color), null, geo);
    }

    private static void DrawArc(DrawingContext ctx, Color color, double cx, double cy, double w, double h, bool upward)
    {
        var geo = new StreamGeometry();
        using (var gctx = geo.Open())
        {
            var start = new Point(cx - w, upward ? cy + h : cy);
            gctx.BeginFigure(start, false, false);
            var sweep = upward ? SweepDirection.Counterclockwise : SweepDirection.Clockwise;
            gctx.ArcTo(new Point(cx + w, upward ? cy + h : cy),
                new Size(w, h), 0, false, sweep, true, false);
        }
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(color), 1.2), geo);
    }

    private static void DrawHeart(DrawingContext ctx, double cx, double cy, double s)
    {
        var geo = new StreamGeometry();
        using (var gctx = geo.Open())
        {
            gctx.BeginFigure(new Point(cx, cy + s), true, true);
            gctx.BezierTo(new Point(cx - s, cy), new Point(cx - s, cy - s), new Point(cx, cy - s * 0.6), true, true);
            gctx.BezierTo(new Point(cx + s, cy - s), new Point(cx + s, cy), new Point(cx, cy + s), true, true);
        }
        ctx.DrawGeometry(new SolidColorBrush(Color.FromArgb(200, 255, 80, 120)), null, geo);
    }

    private static void DrawText(DrawingContext ctx, string text, double x, double y, double size, Color color)
    {
        var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, new SolidColorBrush(color),
            VisualTreeHelper.GetDpi(new DrawingVisual()).PixelsPerDip);
        ctx.DrawText(ft, new Point(x, y));
    }
}
