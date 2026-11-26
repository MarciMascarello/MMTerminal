using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Renders the MMTerminal icon variants (vector, 256-unit canvas).
//   dotnet run --project tools/IconGen -- <outDir> preview       PNG previews of every variant
//   dotnet run --project tools/IconGen -- <file.png> sheet       one comparison sheet (sizes 256/64/32/16, dark and light)
//   dotnet run --project tools/IconGen -- src/MMTerminal/Assets r  write mmterminal.ico (+256 px PNG) for that variant (r = current icon)
//   dotnet run --project tools/IconGen -- <file.png> png:x          one 256 px PNG of a variant (VS Code extensions: x = Mᴹ XLSX Viewer, w = Mᴹ DOCX Viewer)
//   dotnet run --project tools/IconGen -- <file.png> sheet:r,x      comparison sheet of the listed variants
// After switching variants, rebuild (.\build.ps1) so the exe, window and installer pick the new icon.
var outDir = args[0];
var mode = args.Length > 1 ? args[1] : "preview";
string[] all = ["a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l", "m", "n", "o", "p", "q", "r", "s", "x", "w"];
var t = new Thread(() =>
{
    if (mode == "preview")
    {
        foreach (var variant in all)
            foreach (var size in new[] { 256, 32, 16 })
                Save(Render(variant, size), Path.Combine(outDir, $"icon-{variant}-{size}.png"));
    }
    else if (mode == "sheet" || mode.StartsWith("sheet:"))
    {
        Save(Sheet(mode == "sheet" ? ["r"] : mode[6..].Split(',')), outDir);
    }
    else if (mode.StartsWith("png:"))
    {
        Save(Render(mode[4..], 256), outDir);
    }
    else
    {
        WriteIco(mode, Path.Combine(outDir, "mmterminal.ico"));
        Save(Render(mode, 256), Path.Combine(outDir, "mmterminal-256.png"));
    }
});
t.SetApartmentState(ApartmentState.STA);
t.Start();
t.Join();

static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

static BitmapSource Render(string variant, int size)
{
    var accent = C("#3FD1A8");
    var accentDim = C("#2A8F74");
    var visual = new DrawingVisual();
    using (var dc = visual.RenderOpen())
    {
        dc.PushTransform(new ScaleTransform(size / 256.0, size / 256.0));
        var tile = new Rect(8, 8, 240, 240);

        // Small sizes need thicker strokes and fewer details to stay readable.
        var boost = size <= 16 ? 1.5 : size <= 32 ? 1.25 : 1.0;
        var small = size <= 32;
        Pen Stroke(Brush b, double w) => new(b, w * boost)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        };
        Pen StrokeC(Color c, double w) => Stroke(new SolidColorBrush(c), w);
        // Bold geometric M strokes: mitered joins, flat feet.
        Pen MPen(Brush b, double w) => new(b, w * boost)
        {
            StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, LineJoin = PenLineJoin.Miter, MiterLimit = 3,
        };
        void AuroraTile()
        {
            var bg = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
                GradientStops = { new(C("#43E0B4"), 0), new(C("#2F8CE6"), 0.55), new(C("#6C4BE3"), 1) },
            };
            dc.DrawRoundedRectangle(bg, null, tile, 52, 52);
            var gloss = new LinearGradientBrush(Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
            dc.DrawRoundedRectangle(gloss, null, new Rect(8, 8, 240, 120), 52, 52);
        }
        void DarkTile(string top = "#262A33", string bottom = "#14161A")
        {
            var bg = new LinearGradientBrush(C(top), C(bottom), 90);
            dc.DrawRoundedRectangle(bg, new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 4), tile, 52, 52);
        }

        switch (variant)
        {
            case "a":
                DarkTile();
                Zigzag(dc, StrokeC(accentDim, 20), 62, 58, 44, 140);
                Zigzag(dc, StrokeC(accent, 20), 108, 58, 44, 140);
                dc.DrawLine(StrokeC(Colors.White, 18), new Point(168, 196), new Point(204, 196));
                break;

            case "b":
                // Current icon: one big ">" whose arms are the outer strokes of "MM"; the inner strokes meet in the middle.
                DarkTile();
                Poly(dc, StrokeC(accent, 22), (60, 58), (150, 128), (60, 198));
                Poly(dc, StrokeC(accentDim, 22), (60, 100), (98, 128), (60, 156));
                dc.DrawLine(StrokeC(Colors.White, 20), new Point(160, 198), new Point(200, 198));
                break;

            case "c":
                DarkTile();
                Poly(dc, StrokeC(Colors.White, 16), (46, 170), (46, 86), (74, 128), (102, 86), (102, 170));
                Poly(dc, StrokeC(accent, 16), (122, 170), (122, 86), (150, 128), (178, 86), (212, 128), (178, 170));
                dc.DrawLine(StrokeC(accent, 14), new Point(46, 204), new Point(84, 204));
                break;

            case "d":
            {
                // "Aurora": vivid teal → blue → violet tile, bold white prompt with a soft shadow. Pops on any taskbar.
                var bg = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
                    GradientStops = { new(C("#43E0B4"), 0), new(C("#2F8CE6"), 0.55), new(C("#6C4BE3"), 1) },
                };
                dc.DrawRoundedRectangle(bg, null, tile, 52, 52);
                // Glossy light from the top.
                var gloss = new LinearGradientBrush(Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
                dc.DrawRoundedRectangle(gloss, null, new Rect(8, 8, 240, 120), 52, 52);
                var shadow = StrokeC(Color.FromArgb(60, 10, 20, 60), 30);
                Poly(dc, shadow, (72, 74), (142, 132), (72, 190));
                Poly(dc, StrokeC(Colors.White, 28), (72, 68), (142, 126), (72, 184));
                dc.DrawRoundedRectangle(new SolidColorBrush(Colors.White), null, new Rect(150, 170, 58, 22 * boost), 8, 8);
                break;
            }

            case "e":
            {
                // "Neon": near-black glass, the prompt drawn as a glowing tube from mint to magenta.
                DarkTile("#16181E", "#0B0C10");
                var neon = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(60, 60), EndPoint = new Point(210, 200),
                    GradientStops = { new(C("#3FD1A8"), 0), new(C("#39A7FF"), 0.5), new(C("#D05CFF"), 1) },
                };
                if (!small)
                    foreach (var (w, a) in new[] { (64.0, (byte)14), (46.0, (byte)26), (34.0, (byte)44) })
                    {
                        var glow = neon.Clone();
                        glow.Opacity = a / 255.0;
                        Poly(dc, Stroke(glow, w), (70, 66), (144, 128), (70, 190));
                        dc.DrawLine(Stroke(glow, w), new Point(160, 194), new Point(204, 194));
                    }
                Poly(dc, Stroke(neon, 22), (70, 66), (144, 128), (70, 190));
                dc.DrawLine(Stroke(neon, 20), new Point(160, 194), new Point(204, 194));
                // Bright core, like a lit tube.
                if (!small)
                {
                    Poly(dc, StrokeC(Color.FromArgb(150, 255, 255, 255), 6), (70, 66), (144, 128), (70, 190));
                    dc.DrawLine(StrokeC(Color.FromArgb(150, 255, 255, 255), 5), new Point(160, 194), new Point(204, 194));
                }
                break;
            }

            case "f":
            {
                // "Panes": four terminals side by side (MultiExec), the main one lit with the prompt.
                DarkTile();
                var gap = 12.0;
                var cell = (240 - 2 * 22 - gap) / 2;
                double X(int i) => 30 + i * (cell + gap);
                var dim = new SolidColorBrush(C("#2C323D"));
                var lit = new LinearGradientBrush(C("#4BE0B8"), C("#23A886"), 90);
                for (var r = 0; r < 2; r++)
                for (var col = 0; col < 2; col++)
                {
                    var rect = new Rect(X(col), X(r), cell, cell);
                    var main = r == 0 && col == 0;
                    dc.DrawRoundedRectangle(main ? lit : dim, null, rect, 18, 18);
                    var ink = main ? StrokeC(C("#0F2A22"), 14) : StrokeC(Color.FromArgb(small ? (byte)0 : (byte)170, 0x3F, 0xD1, 0xA8), 10);
                    if (main || !small)
                    {
                        var cx = rect.X + cell * 0.3;
                        var cy = rect.Y + cell * 0.5;
                        var s = cell * 0.2;
                        Poly(dc, ink, (cx, cy - s), (cx + s, cy), (cx, cy + s));
                        dc.DrawLine(ink, new Point(cx + s * 1.5, cy + s), new Point(cx + s * 2.6, cy + s));
                    }
                }
                break;
            }

            case "g":
            {
                // "Split": the tile cut diagonally, dark and mint; the prompt crosses the cut in white.
                var clip = new RectangleGeometry(tile, 52, 52);
                dc.PushClip(clip);
                dc.DrawRectangle(new LinearGradientBrush(C("#262A33"), C("#14161A"), 90), null, tile);
                var cut = new StreamGeometry();
                using (var ctx = cut.Open())
                {
                    ctx.BeginFigure(new Point(248, 60), true, true);
                    ctx.PolyLineTo([new Point(248, 248), new Point(60, 248)], true, true);
                }
                dc.DrawGeometry(new LinearGradientBrush(C("#4BE0B8"), C("#1F9E7E"), 90), null, cut);
                dc.Pop();
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), 4), tile, 52, 52);
                Poly(dc, StrokeC(Colors.White, 26), (62, 66), (134, 128), (62, 190));
                dc.DrawLine(StrokeC(C("#10261F"), 22), new Point(156, 196), new Point(204, 196));
                break;
            }

            case "i":
            {
                // "B Aurora": the current double chevron, on the vivid Aurora tile, in white.
                var bg = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
                    GradientStops = { new(C("#43E0B4"), 0), new(C("#2F8CE6"), 0.55), new(C("#6C4BE3"), 1) },
                };
                dc.DrawRoundedRectangle(bg, null, tile, 52, 52);
                var gloss = new LinearGradientBrush(Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
                dc.DrawRoundedRectangle(gloss, null, new Rect(8, 8, 240, 120), 52, 52);
                Poly(dc, StrokeC(Color.FromArgb(60, 10, 20, 60), 26), (60, 64), (150, 134), (60, 204));
                Poly(dc, StrokeC(Colors.White, 22), (60, 58), (150, 128), (60, 198));
                Poly(dc, StrokeC(Color.FromArgb(150, 255, 255, 255), 22), (60, 100), (98, 128), (60, 156));
                dc.DrawLine(StrokeC(Colors.White, 20), new Point(160, 198), new Point(200, 198));
                break;
            }

            case "j":
            {
                // "B Neon": the current double chevron as a glowing tube.
                DarkTile("#16181E", "#0B0C10");
                var neon = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(60, 60), EndPoint = new Point(210, 200),
                    GradientStops = { new(C("#3FD1A8"), 0), new(C("#39A7FF"), 0.5), new(C("#D05CFF"), 1) },
                };
                void Tube(double w, double opacity)
                {
                    var b = neon.Clone();
                    b.Opacity = opacity;
                    Poly(dc, Stroke(b, w), (60, 58), (150, 128), (60, 198));
                    Poly(dc, Stroke(b, w), (60, 100), (98, 128), (60, 156));
                    dc.DrawLine(Stroke(b, w), new Point(160, 198), new Point(200, 198));
                }
                if (!small)
                    foreach (var (w, a) in new[] { (60.0, 0.06), (44.0, 0.11), (32.0, 0.18) }) Tube(w, a);
                Tube(20, 1);
                if (!small)
                {
                    var core = StrokeC(Color.FromArgb(140, 255, 255, 255), 5);
                    Poly(dc, core, (60, 58), (150, 128), (60, 198));
                    Poly(dc, core, (60, 100), (98, 128), (60, 156));
                    dc.DrawLine(core, new Point(160, 198), new Point(200, 198));
                }
                break;
            }

            // ---- The "M" family: Marciel Mascarello, MM everywhere ----

            case "k":
            {
                // "M^M Aurora": a big M raised to the power of M, white on the Aurora tile.
                AuroraTile();
                M(dc, MPen(new SolidColorBrush(Color.FromArgb(55, 10, 20, 60)), 30), 44, 88, 128, 116); // soft shadow
                M(dc, MPen(Brushes.White, 30), 40, 82, 128, 116);
                M(dc, MPen(Brushes.White, small ? 18 : 14), 180, 46, small ? 50 : 44, small ? 50 : 42);
                break;
            }

            case "l":
            {
                // "M^M": mint M with the white exponent M, on the dark tile.
                DarkTile();
                var mint = new LinearGradientBrush(C("#5BE6C0"), C("#26A585"), 90);
                M(dc, MPen(mint, 30), 40, 82, 128, 116);
                M(dc, MPen(Brushes.White, small ? 18 : 14), 180, 46, small ? 50 : 44, small ? 50 : 42);
                break;
            }

            case "m":
            {
                // "M^M Neon": the M and its exponent as lit tubes (mint → blue, and magenta).
                DarkTile("#16181E", "#0B0C10");
                var tube = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(40, 80), EndPoint = new Point(170, 200),
                    GradientStops = { new(C("#3FD1A8"), 0), new(C("#39A7FF"), 1) },
                };
                var pink = new SolidColorBrush(C("#D05CFF"));
                void Lit(Brush b, double x, double top, double w, double h, double width)
                {
                    if (!small)
                        foreach (var (extra, op) in new[] { (18.0, 0.10), (9.0, 0.20) })
                        {
                            var glow = b.Clone();
                            glow.Opacity = op;
                            M(dc, MPen(glow, width + extra), x, top, w, h);
                        }
                    M(dc, MPen(b, width), x, top, w, h);
                    if (!small) M(dc, MPen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), width * 0.25), x, top, w, h);
                }
                Lit(tube, 46, 90, 118, 108, 20);
                Lit(pink, 184, 50, small ? 48 : 40, small ? 48 : 38, small ? 16 : 11);
                break;
            }

            case "n":
            {
                // "MM Eco": a white M with a second M right behind it, like its shadow — MM with depth.
                DarkTile();
                M(dc, MPen(new SolidColorBrush(accentDim), 30), 76, 60, 128, 120);
                M(dc, MPen(new SolidColorBrush(accent), 30), 64, 72, 128, 120);
                M(dc, MPen(Brushes.White, 30), 52, 84, 128, 120);
                break;
            }

            case "o":
            {
                // "MM Eco Aurora": the same echo on the Aurora tile; the back M is a translucent navy ghost.
                AuroraTile();
                M(dc, MPen(new SolidColorBrush(Color.FromArgb(90, 20, 30, 90)), 30), 80, 60, 124, 118);
                M(dc, MPen(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 30), 66, 72, 124, 118);
                M(dc, MPen(Brushes.White, 30), 52, 84, 124, 118);
                break;
            }

            case "p":
            {
                // "MM Contorno": a solid white M in front of a second M drawn only as its outline.
                DarkTile();
                // The back M as the solid shape of its stroke, then only that shape's edge is drawn.
                var backPen = MPen(Brushes.Black, 30);
                // Outlined = the union of the widened stroke, so the overlaps at the joins disappear.
                var outlined = MGeometry(84, 58, 124, 118, backPen.Thickness).GetWidenedPathGeometry(backPen).GetOutlinedPathGeometry();
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(accent), 6 * boost) { LineJoin = PenLineJoin.Miter }, outlined);
                // A tile-colored halo separates the front M from the outline where they cross.
                M(dc, MPen(new SolidColorBrush(C("#1C1F26")), 44), 44, 90, 124, 118);
                M(dc, MPen(Brushes.White, 30), 44, 90, 124, 118);
                break;
            }

            case "q":
            {
                // "M^M terminal": M^M on the dark tile with the prompt cursor blinking after the exponent.
                DarkTile();
                M(dc, MPen(new SolidColorBrush(accent), 30), 36, 82, 124, 116);
                M(dc, MPen(Brushes.White, small ? 18 : 14), 172, 46, small ? 48 : 42, small ? 48 : 40);
                dc.DrawRoundedRectangle(new SolidColorBrush(Colors.White), null, new Rect(174, 180, 50, 18 * boost), 4, 4);
                break;
            }

            case "r":
            case "s":
            {
                // "M^M >_ Neon": M raised to M plus the prompt, laid out like Q but a little smaller,
                // drawn as lit tubes in the colors of E (mint → blue → magenta).
                // r: one gradient runs through everything; s: M in mint/blue, exponent and prompt in magenta.
                DarkTile("#16181E", "#0B0C10");
                var neon = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(50, 60), EndPoint = new Point(214, 204),
                    GradientStops = { new(C("#3FD1A8"), 0), new(C("#39A7FF"), 0.5), new(C("#D05CFF"), 1) },
                };
                var cool = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(44, 90), EndPoint = new Point(150, 196),
                    GradientStops = { new(C("#3FD1A8"), 0), new(C("#39A7FF"), 1) },
                };
                var pink = new SolidColorBrush(C("#D05CFF"));
                var mainBrush = variant == "r" ? neon : cool;
                var accentBrush = variant == "r" ? (Brush)neon : pink;

                // Everything is drawn through this, so the glow layers match the tubes exactly.
                void Tube(Brush b, double width, Action<Pen> draw)
                {
                    if (!small)
                        foreach (var (extra, op) in new[] { (30.0, 0.07), (17.0, 0.14), (8.0, 0.24) })
                        {
                            var glow = b.Clone();
                            glow.Opacity = op;
                            draw(Stroke(glow, width + extra));
                        }
                    draw(Stroke(b, width));
                    if (!small) draw(StrokeC(Color.FromArgb(150, 255, 255, 255), Math.Max(3, width * 0.26)));
                }

                // Big M.
                // The glow layers reuse the core geometry, so they stay centered on the tube.
                var bigM = MGeometry(40, 98, 94, 88, 18 * boost);
                Tube(mainBrush, 18, pen => dc.DrawGeometry(null, pen, bigM));
                // Exponent M.
                var ex = small ? 1.2 : 1.0;
                var expM = MGeometry(148, 60, 40 * ex, 36 * ex, (small ? 13 : 10) * boost);
                Tube(accentBrush, small ? 13 : 10, pen => dc.DrawGeometry(null, pen, expM));
                // The prompt ">_" where Q had its cursor.
                Tube(accentBrush, small ? 15 : 13, pen =>
                {
                    Poly(dc, pen, (150, 138), (176, 162), (150, 186));
                    dc.DrawLine(pen, new Point(184, 186), new Point(216, 186));
                });
                break;
            }

            case "x":
            case "w":
            {
                // The VS Code viewers: R's layout and neon tubes in the Office app's color, with its letter where the
                // terminal has its prompt. x = Mᴹ XLSX Viewer (Excel green, "X"), w = Mᴹ DOCX Viewer (Word blue, "W").
                var word = variant == "w";
                if (word) DarkTile("#141821", "#0A0C11");
                else DarkTile("#141A16", "#0A0D0B");
                var green = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(50, 60), EndPoint = new Point(214, 204),
                    GradientStops = word
                        ? new GradientStopCollection { new(C("#9DD0FF"), 0), new(C("#4C9BF0"), 0.5), new(C("#2B6BD6"), 1) }
                        : new GradientStopCollection { new(C("#8CF5B8"), 0), new(C("#33C481"), 0.5), new(C("#16A35A"), 1) },
                };
                void Tube(Brush b, double width, Action<Pen> draw)
                {
                    if (!small)
                        foreach (var (extra, op) in new[] { (30.0, 0.07), (17.0, 0.14), (8.0, 0.24) })
                        {
                            var glow = b.Clone();
                            glow.Opacity = op;
                            draw(Stroke(glow, width + extra));
                        }
                    draw(Stroke(b, width));
                    if (!small) draw(StrokeC(Color.FromArgb(150, 255, 255, 255), Math.Max(3, width * 0.26)));
                }
                var bigM = MGeometry(40, 98, 94, 88, 18 * boost);
                Tube(green, 18, pen => dc.DrawGeometry(null, pen, bigM));
                var ex = small ? 1.2 : 1.0;
                var expM = MGeometry(148, 60, 40 * ex, 36 * ex, (small ? 13 : 10) * boost);
                Tube(green, small ? 13 : 10, pen => dc.DrawGeometry(null, pen, expM));
                // The letter in the same box as the terminal's ">_".
                Tube(green, word ? (small ? 13 : 12) : (small ? 15 : 14), pen =>
                {
                    if (word)
                    {
                        Poly(dc, pen, (150, 138), (163, 190), (181, 152), (199, 190), (212, 138));
                        return;
                    }
                    dc.DrawLine(pen, new Point(154, 138), new Point(208, 190));
                    dc.DrawLine(pen, new Point(208, 138), new Point(154, 190));
                });
                break;
            }

            case "pu":
            case "pv":
            {
                // Mᴹ CedolinePublisher: exactly R (same M, same exponent), with an arrow going up (publish) in the box
                // where the terminal has its prompt. pu = R's neon; pv = gold (current icon).
                var goldTubes = variant == "pv";
                DarkTile(goldTubes ? "#1C1912" : "#16181E", goldTubes ? "#0D0B08" : "#0B0C10");
                var neon = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(50, 60), EndPoint = new Point(214, 204),
                    GradientStops = goldTubes
                        ? new GradientStopCollection { new(C("#FFF0B3"), 0), new(C("#F7C34A"), 0.5), new(C("#E58A2B"), 1) }
                        : new GradientStopCollection { new(C("#3FD1A8"), 0), new(C("#39A7FF"), 0.5), new(C("#D05CFF"), 1) },
                };
                void Tube(double width, Action<Pen> draw)
                {
                    if (!small)
                        foreach (var (extra, op) in new[] { (30.0, 0.07), (17.0, 0.14), (8.0, 0.24) })
                        {
                            var glow = neon.Clone();
                            glow.Opacity = op;
                            draw(Stroke(glow, width + extra));
                        }
                    draw(Stroke(neon, width));
                    if (!small) draw(StrokeC(Color.FromArgb(150, 255, 255, 255), Math.Max(3, width * 0.26)));
                }
                var bigM = MGeometry(40, 98, 94, 88, 18 * boost);
                Tube(18, pen => dc.DrawGeometry(null, pen, bigM));
                var ex = small ? 1.2 : 1.0;
                var expM = MGeometry(148, 60, 40 * ex, 36 * ex, (small ? 13 : 10) * boost);
                Tube(small ? 13 : 10, pen => dc.DrawGeometry(null, pen, expM));
                Tube(small ? 15 : 13, pen => Arrow(dc, pen, 183, 190, 52, 13));
                break;
            }

            case "pe":
            case "pg":
            case "ph":
            case "pk":
            case "pn":
            {
                // Mᴹ CedolinePublisher (D:\x.TD\CedolineWeb): R's layout, a "€" where the terminal has its prompt
                // (the payslips) and an arrow going up (published to the portal).
                //   pe = R's neon (mint → blue → magenta), arrow beside the exponent
                //   pg = the same in gold/amber (money)
                //   ph = neon, € and a small arrow side by side in the prompt box
                //   pk = gold, the arrow rising out of the € through the exponent's side
                //   pn = pk in R's neon (chosen for Mᴹ CedolinePublisher)
                var gold = variant is "pg" or "pk";
                DarkTile(gold ? "#1C1912" : "#16181E", gold ? "#0D0B08" : "#0B0C10");
                var brush = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(50, 60), EndPoint = new Point(214, 204),
                    GradientStops = gold
                        ? new GradientStopCollection { new(C("#FFF0B3"), 0), new(C("#F7C34A"), 0.5), new(C("#E58A2B"), 1) }
                        : new GradientStopCollection { new(C("#3FD1A8"), 0), new(C("#39A7FF"), 0.5), new(C("#D05CFF"), 1) },
                };
                void Tube(Brush b, double width, Action<Pen> draw)
                {
                    if (!small)
                        foreach (var (extra, op) in new[] { (30.0, 0.07), (17.0, 0.14), (8.0, 0.24) })
                        {
                            var glow = b.Clone();
                            glow.Opacity = op;
                            draw(Stroke(glow, width + extra));
                        }
                    draw(Stroke(b, width));
                    if (!small) draw(StrokeC(Color.FromArgb(150, 255, 255, 255), Math.Max(3, width * 0.26)));
                }
                var bigM = MGeometry(40, 98, 94, 88, 18 * boost);
                Tube(brush, 18, pen => dc.DrawGeometry(null, pen, bigM));
                var ex = small ? 1.2 : 1.0;
                var expM = MGeometry(148, 60, 40 * ex, 36 * ex, (small ? 13 : 10) * boost);
                Tube(brush, small ? 13 : 10, pen => dc.DrawGeometry(null, pen, expM));

                var sideBySide = variant == "ph";
                var (ecx, ecy, er) = sideBySide ? (172.0, 163.0, 20.0) : (186.0, 162.0, 26.0);
                Tube(brush, small ? 13 : (sideBySide ? 10 : 12), pen => Euro(dc, pen, ecx, ecy, er, small));
                Tube(brush, small ? 12 : 10, pen =>
                {
                    if (sideBySide) Arrow(dc, pen, 210, 186, 50, 9);
                    else if (variant is "pk" or "pn") Arrow(dc, pen, 222, 150, 62, 11);
                    else Arrow(dc, pen, 214, 122, 58, 11);
                });
                break;
            }

            case "h":
            {
                // "Signal": the prompt sending waves to the right — a remote terminal (SSH/RDP) at a glance.
                DarkTile();
                Poly(dc, StrokeC(accent, 24), (56, 72), (120, 128), (56, 184));
                dc.DrawLine(StrokeC(Colors.White, 20), new Point(62, 212), new Point(104, 212));
                var arcs = small ? new[] { (46.0, (byte)255) } : new[] { (40.0, (byte)255), (74.0, (byte)150), (108.0, (byte)70) };
                foreach (var (r, a) in arcs)
                {
                    var arc = new StreamGeometry();
                    using (var ctx = arc.Open())
                    {
                        var start = new Point(120 + r * Math.Cos(-0.75), 128 + r * Math.Sin(-0.75));
                        var end = new Point(120 + r * Math.Cos(0.75), 128 + r * Math.Sin(0.75));
                        ctx.BeginFigure(start, false, false);
                        ctx.ArcTo(end, new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
                    }
                    dc.DrawGeometry(null, StrokeC(Color.FromArgb(a, accent.R, accent.G, accent.B), 16), arc);
                }
                break;
            }
        }
        dc.Pop();
    }
    var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
    bmp.Render(visual);
    return bmp;
}

/// <summary>Every variant at the sizes Windows shows it, on a dark and a light background (two columns).</summary>
static BitmapSource Sheet(string[] variants)
{
    string Name(string v) => v switch
    {
        "b" => "B · atual",
        "i" => "I · B Aurora",
        "j" => "J · B Neon",
        "d" => "D · Aurora",
        "e" => "E · Neon",
        "f" => "F · Painéis",
        "g" => "G · Diagonal",
        "h" => "H · Sinal",
        "k" => "K · M elevado a M · Aurora",
        "l" => "L · M elevado a M",
        "m" => "M · M elevado a M · Neon",
        "n" => "N · MM Eco",
        "o" => "O · MM Eco · Aurora",
        "p" => "P · MM Contorno",
        "q" => "Q · M elevado a M + cursor",
        "r" => "R · M elevado a M >_ · Neon",
        "s" => "S · M elevado a M >_ · Neon bicolor",
        "x" => "X · Mᴹ XLSX Viewer · Neon verde",
        "w" => "W · Mᴹ DOCX Viewer · Neon azul",
        "pu" => "PU · Publisher · M elevado a M + seta · Neon",
        "pv" => "PV · Publisher · M elevado a M + seta · Ouro",
        "pe" => "PE · Publisher · € + seta · Neon",
        "pg" => "PG · Publisher · € + seta · Ouro",
        "ph" => "PH · Publisher · € e seta lado a lado",
        "pk" => "PK · Publisher · seta saindo do € · Ouro",
        "pn" => "PN · Publisher · seta saindo do € · Neon",
        _ => v.ToUpperInvariant(),
    };
    const int cellW = 720, cellH = 320;
    var rows = (variants.Length + 1) / 2;
    var visual = new DrawingVisual();
    using (var dc = visual.RenderOpen())
    {
        dc.DrawRectangle(new SolidColorBrush(C("#101216")), null, new Rect(0, 0, cellW * 2, cellH * rows));
        var bold = new Typeface("Segoe UI Semibold");
        var regular = new Typeface("Segoe UI");
        for (var i = 0; i < variants.Length; i++)
        {
            var x0 = (i % 2) * cellW;
            var y0 = (i / 2) * cellH;
            var v = variants[i];
            dc.DrawText(new FormattedText(Name(v), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold, 24,
                Brushes.White, 1.0), new Point(x0 + 24, y0 + 12));
            dc.DrawImage(Render(v, 256), new Rect(x0 + 24, y0 + 52, 256, 256));
            for (var s = 0; s < 2; s++)
            {
                var strip = new Rect(x0 + 300, y0 + 58 + s * 126, 396, 114);
                dc.DrawRoundedRectangle(new SolidColorBrush(s == 0 ? C("#1F1F1F") : C("#F3F3F3")), null, strip, 10, 10);
                var x = strip.X + 20;
                foreach (var size in new[] { 64, 48, 32, 24, 16 })
                {
                    dc.DrawImage(Render(v, size), new Rect(x, strip.Y + (strip.Height - size) / 2, size, size));
                    x += size + 22;
                }
                dc.DrawText(new FormattedText(s == 0 ? "escuro" : "claro", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    regular, 13, s == 0 ? Brushes.Gray : Brushes.DimGray, 1.0), new Point(strip.Right - 52, strip.Bottom - 22));
            }
        }
    }
    var bmp = new RenderTargetBitmap(cellW * 2, cellH * rows, 96, 96, PixelFormats.Pbgra32);
    bmp.Render(visual);
    return bmp;
}

// An upright "M" in the box (x, top, w, h): two legs and a valley reaching 60 % down.
static void M(DrawingContext dc, Pen pen, double x, double top, double w, double h) =>
    dc.DrawGeometry(null, pen, MGeometry(x, top, w, h, pen.Thickness));

// The M's center line, inset by half the stroke so the feet stay inside the box and the peaks stay sharp.
static PathGeometry MGeometry(double x, double top, double w, double h, double thickness)
{
    var half = thickness / 2;
    var figure = new PathFigure { StartPoint = new Point(x + half, top + h), IsClosed = false };
    figure.Segments.Add(new PolyLineSegment(
        [new Point(x + half, top + half), new Point(x + w / 2, top + h * 0.6), new Point(x + w - half, top + half), new Point(x + w - half, top + h)], true) { IsSmoothJoin = true });
    return new PathGeometry([figure]);
}

// "€": an open circle (gap on the right) and two bars crossing its left side; at 16/32 px a single bar stays readable.
static void Euro(DrawingContext dc, Pen pen, double cx, double cy, double r, bool small)
{
    var a = 42 * Math.PI / 180;
    var arc = new StreamGeometry();
    using (var ctx = arc.Open())
    {
        ctx.BeginFigure(new Point(cx + r * Math.Cos(a), cy - r * Math.Sin(a)), false, false);
        ctx.ArcTo(new Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a)), new Size(r, r), 0, true, SweepDirection.Counterclockwise, true, true);
    }
    dc.DrawGeometry(null, pen, arc);
    var left = cx - r - r * 0.42;
    var right = cx + r * 0.22;
    if (small)
        dc.DrawLine(pen, new Point(left, cy), new Point(right, cy));
    else
    {
        dc.DrawLine(pen, new Point(left, cy - r * 0.26), new Point(right, cy - r * 0.26));
        dc.DrawLine(pen, new Point(left, cy + r * 0.26), new Point(right, cy + r * 0.26));
    }
}

// An upward arrow whose shaft starts at (x, bottom) and is "length" tall.
static void Arrow(DrawingContext dc, Pen pen, double x, double bottom, double length, double head)
{
    var top = bottom - length;
    dc.DrawLine(pen, new Point(x, bottom), new Point(x, top));
    Poly(dc, pen, (x - head * 1.3, top + head * 1.3), (x, top), (x + head * 1.3, top + head * 1.3));
}

// A sideways "M": starts top-left, peaks twice to the right, ends bottom-left.
static void Zigzag(DrawingContext dc, Pen pen, double x, double y, double depth, double height)
{
    var q = height / 4;
    Poly(dc, pen, (x, y), (x + depth, y + q), (x, y + 2 * q), (x + depth, y + 3 * q), (x, y + 4 * q));
}

static void Poly(DrawingContext dc, Pen pen, params (double X, double Y)[] points)
{
    var geometry = new StreamGeometry();
    using (var ctx = geometry.Open())
    {
        ctx.BeginFigure(new Point(points[0].X, points[0].Y), false, false);
        ctx.PolyLineTo(points.Skip(1).Select(p => new Point(p.X, p.Y)).ToList(), true, true);
    }
    dc.DrawGeometry(null, pen, geometry);
}

static void Save(BitmapSource bmp, string path)
{
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(bmp));
    using var fs = File.Create(path);
    encoder.Save(fs);
}

/// <summary>ICO with PNG-compressed frames (supported since Vista) for every size Windows asks for.</summary>
static void WriteIco(string variant, string path)
{
    int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    var frames = sizes.Select(s =>
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Render(variant, s)));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return (Size: s, Data: ms.ToArray());
    }).ToList();

    using var fs = File.Create(path);
    using var w = new BinaryWriter(fs);
    w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)frames.Count);
    var offset = 6 + 16 * frames.Count;
    foreach (var f in frames)
    {
        w.Write((byte)(f.Size >= 256 ? 0 : f.Size)); w.Write((byte)(f.Size >= 256 ? 0 : f.Size));
        w.Write((byte)0); w.Write((byte)0); w.Write((ushort)1); w.Write((ushort)32);
        w.Write(f.Data.Length); w.Write(offset);
        offset += f.Data.Length;
    }
    foreach (var f in frames) w.Write(f.Data);
}
