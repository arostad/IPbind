using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;

// Measures the visible gap between an Inno checkbox glyph and its label.
// Coordinates are pixels relative to the captured window.
static class InnoCheckboxGap
{
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);

    static Bitmap bmp;
    static int dpi;
    static double S { get { return dpi / 96.0; } }

    static int Diff(Color a, Color b)
    {
        return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
    }

    static Color Background(int l, int t, int r, int b)
    {
        var counts = new Dictionary<int, int>();
        int best = 0, bestCount = -1;
        for (int y = t; y <= b; y++)
            for (int x = l; x <= r; x++)
            {
                int k = bmp.GetPixel(x, y).ToArgb();
                int n;
                counts.TryGetValue(k, out n);
                counts[k] = ++n;
                if (n > bestCount) { bestCount = n; best = k; }
            }
        return Color.FromArgb(best);
    }

    static int Clamp(int v, int max) { return Math.Max(0, Math.Min(max, v)); }

    static bool Column(int x, int t, int b, Color bg)
    {
        for (int y = t; y <= b; y++)
            if (Diff(bmp.GetPixel(x, y), bg) > 90) return true;
        return false;
    }

    // args: dpi | hwnd:<handle> ... first arg
    // image, dpi or hwnd:N, page name, then repeated regions:
    // boxLeft boxTop boxRight boxBottom labelLeft labelTop labelRight labelBottom
    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--dpi")
            {
                SetThreadDpiAwarenessContext(new IntPtr(-4));
                Console.WriteLine(GetDpiForWindow(new IntPtr(long.Parse(args[1], CultureInfo.InvariantCulture))));
                return 0;
            }
            if (args.Length == 8 && args[2].StartsWith("list:"))
            {
                using (bmp = new Bitmap(args[0]))
                {
                    SetThreadDpiAwarenessContext(new IntPtr(-4));
                    dpi = args[1].StartsWith("hwnd:")
                        ? (int)GetDpiForWindow(new IntPtr(long.Parse(args[1].Substring(5), CultureInfo.InvariantCulture)))
                        : int.Parse(args[1], CultureInfo.InvariantCulture);
                    if (dpi <= 0) throw new Exception("unknown DPI");
                    // Inset to exclude the checklist border.
                    int inset = Math.Max(2, (int)Math.Round(2 * S));
                    int l = Clamp(int.Parse(args[3]) + inset, bmp.Width - 1);
                    int t = Clamp(int.Parse(args[4]) + inset, bmp.Height - 1);
                    int r = Clamp(int.Parse(args[5]) - 1 - inset, bmp.Width - 1);
                    int b = Clamp(int.Parse(args[6]) - 1 - inset, bmp.Height - 1);
                    int expected = int.Parse(args[7]);
                    Color bg = Background(l, t, r, b);
                    int found = 0, bad = 0;
                    int y = t;
                    while (y <= b)
                    {
                        if (!Row(y, l, r, bg)) { y++; continue; }
                        int start = y;
                        while (y + 1 <= b && Row(y + 1, l, r, bg)) y++;
                        int end = y++;
                        // Tasks lists also contain group headings, which start to
                        // the left of the indented checkbox glyphs.
                        int first = l;
                        while (first <= r && !Column(first, start, end, bg)) first++;
                        if (args[2] == "list:tasks" && end - start + 1 < 12 * S) continue;
                        if (args[2] == "list:tasks")
                        {
                            // A heading is followed by words; identify a checkbox by
                            // its nearly square closed outline.
                            if (!LooksLikeBox(first, start, end, bg)) continue;
                        }
                        found++;
                        if (!Measure(args[2].Substring(5), new int[] { l, start, r + 1, end + 1, l, start, r + 1, end + 1 })) bad++;
                    }
                    if (found != expected)
                    {
                        Console.WriteLine("FAIL Inno checkbox gap " + args[2] + ": found " + found + " checkboxes, expected " + expected);
                        return 1;
                    }
                    return bad == 0 ? 0 : 1;
                }
            }
            if (args.Length < 11 || (args.Length - 3) % 8 != 0)
                throw new ArgumentException("usage: image dpi|hwnd:N page boxL boxT boxR boxB labelL labelT labelR labelB ...");
            string page = args[2];
            SetThreadDpiAwarenessContext(new IntPtr(-4));
            dpi = args[1].StartsWith("hwnd:")
                ? (int)GetDpiForWindow(new IntPtr(long.Parse(args[1].Substring(5), CultureInfo.InvariantCulture)))
                : int.Parse(args[1], CultureInfo.InvariantCulture);
            if (dpi <= 0) throw new Exception("unknown DPI");
            using (bmp = new Bitmap(args[0]))
            {
                int fails = 0;
                for (int i = 3; i < args.Length; i += 8)
                {
                    int[] v = new int[8];
                    for (int j = 0; j < 8; j++) v[j] = int.Parse(args[i + j], CultureInfo.InvariantCulture);
                    if (!Measure(page, v)) fails++;
                }
                return fails == 0 ? 0 : 1;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL Inno checkbox gap check: " + ex.Message);
            return 2;
        }
    }

    static bool Row(int y, int l, int r, Color bg)
    {
        for (int x = l; x <= r; x++)
            if (Diff(bmp.GetPixel(x, y), bg) > 90) return true;
        return false;
    }

    static bool LooksLikeBox(int x, int t, int b, Color bg)
    {
        int h = b - t + 1;
        if (h < 9 * S || h > 18 * S) return false;
        int middle = (t + b) / 2;
        // A checklist checkbox starts at the left edge of its row.
        for (int w = (int)Math.Round(9 * S); w <= (int)Math.Round(18 * S); w++)
        {
            if (x + w >= bmp.Width) break;
            int right = x + w;
            int vertical = 0;
            for (int y = t + 2; y <= b - 2; y++)
                if (Diff(bmp.GetPixel(right, y), bg) > 90) vertical++;
            if (vertical >= (b - t - 3) - 1 && !Column(right + 1, t, b, bg) && !Column(right + 2, t, b, bg))
                return true;
        }
        return false;
    }

    sealed class Component
    {
        public int L = int.MaxValue, T = int.MaxValue, R = -1, B = -1, Count;
    }

    // Connected components separate the solid checkbox from the dotted focus
    // rectangle Windows draws around the focused checkbox.
    static bool MeasureUninstall(string page, int[] v, int l, int t, int r, int b, Color bg)
    {
        int w = r - l + 1, h = b - t + 1;
        var seen = new bool[w * h];
        var comps = new List<Component>();
        for (int y = t; y <= b; y++)
        for (int x = l; x <= r; x++)
        {
            int id = (y - t) * w + x - l;
            if (seen[id]) continue;
            seen[id] = true;
            if (Diff(bmp.GetPixel(x, y), bg) <= 90) continue;
            var c = new Component();
            var q = new Queue<int>();
            q.Enqueue(id);
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                int cx = cur % w, cy = cur / w;
                c.L = Math.Min(c.L, cx + l); c.R = Math.Max(c.R, cx + l);
                c.T = Math.Min(c.T, cy + t); c.B = Math.Max(c.B, cy + t);
                c.Count++;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    // Use 4-neighbours so diagonal focus dots stay separate.
                    if (dx != 0 && dy != 0) continue;
                    int nx = cx + dx, ny = cy + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int ni = ny * w + nx;
                    if (seen[ni]) continue;
                    seen[ni] = true;
                    if (Diff(bmp.GetPixel(nx + l, ny + t), bg) > 90) q.Enqueue(ni);
                }
            }
            comps.Add(c);
        }

        Component glyph = null;
        foreach (var c in comps)
        {
            int cw = c.R - c.L + 1, ch = c.B - c.T + 1;
            if (cw >= 8 * S && cw <= 22 * S && ch >= 8 * S && ch <= 22 * S &&
                Math.Abs(cw - ch) <= 3 * S && c.L <= v[2])
            {
                if (glyph == null || c.L < glyph.L) glyph = c;
            }
        }
        if (glyph == null)
        {
            Console.WriteLine("FAIL Inno checkbox gap " + page + ": checkbox glyph not found");
            return false;
        }

        int tl = int.MaxValue, tt = int.MaxValue, tb = -1;
        foreach (var c in comps)
        {
            if (c == glyph || c.L <= glyph.R) continue;
            int cw = c.R - c.L + 1, ch = c.B - c.T + 1;
            // The uninstall prompt renders its text in a separate label control.
            // Everything outside that control is the checkbox or its focus rectangle.
            bool separateLabel = v[4] > v[0] && v[6] > v[2];
            if (separateLabel && c.L < v[4]) continue;
            // Ignore focus-rectangle fragments, which are only a few pixels,
            // unless they begin inside the separate label.
            if (c.L < v[4] && cw <= 2 && ch <= 2) continue;
            if (c.Count <= 2 && c.L < v[4]) continue;
            if (c.L >= v[4] - (int)Math.Round(2 * S) || c.L >= v[2])
                tl = Math.Min(tl, c.L);
        }
        if (tl != int.MaxValue)
        {
            foreach (var c in comps)
            {
                if (c == glyph || c.L < tl || c.L > tl + (int)Math.Round(30 * S)) continue;
                if (c.T > glyph.B) continue; // wrapped text on the next line
                tt = Math.Min(tt, c.T);
                tb = Math.Max(tb, c.B);
            }
        }

        if (v[4] > v[0] && v[6] > v[2])
        {
            // Separate label control: measure its own pixels. A focus-rectangle
            // dot just left of the label must not hide the label's first letter.
            tl = int.MaxValue; tt = int.MaxValue; tb = -1;
            int lineTop = Math.Max(t, glyph.T - (int)Math.Ceiling(2 * S));
            int lineBottom = Math.Min(b, glyph.B + (int)Math.Ceiling(2 * S));
            int labelLeft = Math.Max(l, v[4]);
            int labelRight = Math.Min(r, v[6] - 1);
            for (int x = labelLeft; x <= labelRight && tl == int.MaxValue; x++)
                if (Column(x, lineTop, lineBottom, bg)) tl = x;
            if (tl != int.MaxValue)
            {
                int endX = Math.Min(labelRight, tl + (int)Math.Round(30 * S));
                for (int y = lineTop; y <= lineBottom; y++)
                    if (Row(y, tl, endX, bg))
                    {
                        tt = Math.Min(tt, y);
                        tb = Math.Max(tb, y);
                    }
            }
        }

        // The first letter may be AA/antialiased; require a visible label.
        double gap = tl == int.MaxValue ? 999 : (tl - glyph.R - 1) / S;
        bool ok = tl != int.MaxValue && gap >= 6.0 && gap <= 10.0;
        string extra = "";
        if (tl != int.MaxValue)
        {
            double offset = ((glyph.T + glyph.B) / 2.0 - (tt + tb) / 2.0) / S;
            extra = string.Format(CultureInfo.InvariantCulture, " centerOffset={0:0.00}DIP", offset);
            if (Math.Abs(offset) > 4.0) ok = false;
            if (tl < v[4]) { ok = false; extra += " label-overlap"; }
            int lb = Clamp(v[7] - 1, bmp.Height - 1), lt = Clamp(v[5], bmp.Height - 1);
            int lr = Clamp(v[6] - 1, bmp.Width - 1);
            if (Column(lr, lt, lb, bg) || v[6] > bmp.Width || v[7] > bmp.Height)
            {
                ok = false;
                extra += " label-clipped";
            }
        }
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "{0} Inno checkbox gap {1} dpi={2}: glyph x={3}..{4} y={5}..{6}, label x={7}, gap={8:0.00} DIP (want 6-10){9}",
            ok ? "PASS" : "FAIL", page, dpi, glyph.L, glyph.R, glyph.T, glyph.B, tl, gap, extra));
        return ok;
    }

    static bool Measure(string page, int[] v)
    {
        bool uninstall = page.StartsWith("uninst");
        int l = Clamp(Math.Min(v[0], v[4]), bmp.Width - 1);
        int r = Clamp(Math.Max(v[2], v[6]) - 1, bmp.Width - 1);
        int t, b;
        if (uninstall)
        {
            // First text line only; the label may wrap.
            t = Math.Min(v[1], v[5]);
            b = Math.Max(v[3] - 1, Math.Min(v[7] - 1, v[5] + (int)Math.Round(16 * S)));
        }
        else { t = Math.Min(v[1], v[5]); b = Math.Max(v[3], v[7]) - 1; }
        t = Clamp(t, bmp.Height - 1);
        b = Clamp(b, bmp.Height - 1);
        if (r <= l || b <= t) throw new Exception("empty region for " + page);
        Color bg = Background(l, t, r, b);
        if (uninstall) return MeasureUninstall(page, v, l, t, r, b, bg);

        int gl = -1;
        for (int x = l; x <= r; x++)
            if (Column(x, t, b, bg)) { gl = x; break; }
        if (gl < 0) throw new Exception("checkbox glyph not found on " + page);

        int gr = gl;
        int split = Math.Max(2, (int)Math.Round(3 * S));
        int blank = 0;
        for (int x = gl + 1; x <= r; x++)
        {
            if (Column(x, t, b, bg)) { gr = x; blank = 0; }
            else if (++blank >= split) break;
        }

        int tl = -1;
        for (int x = gr + 1; x <= r; x++)
            if (Column(x, t, b, bg)) { tl = x; break; }

        int gt = int.MaxValue, gb = -1, tt = int.MaxValue, tb = -1;
        for (int y = t; y <= b; y++)
        {
            for (int x = gl; x <= gr; x++)
                if (Diff(bmp.GetPixel(x, y), bg) > 90) { gt = Math.Min(gt, y); gb = Math.Max(gb, y); }
            if (tl >= 0)
                for (int x = tl; x <= Math.Min(r, tl + (int)Math.Round(30 * S)); x++)
                    if (Diff(bmp.GetPixel(x, y), bg) > 90) { tt = Math.Min(tt, y); tb = Math.Max(tb, y); }
        }

        double gap = tl < 0 ? 999 : (tl - gr - 1) / S;
        int gw = gr - gl + 1, gh = gb - gt + 1;
        bool square = gw >= 8 * S && gw <= 20 * S && gh >= 8 * S && gh <= 20 * S && Math.Abs(gw - gh) <= 3 * S;
        bool ok = tl >= 0 && square && gap >= 6.0 && gap <= 10.0;
        string extra = "";
        if (uninstall && tl >= 0)
        {
            double offset = ((gt + gb) / 2.0 - (tt + tb) / 2.0) / S;
            extra = string.Format(CultureInfo.InvariantCulture, " centerOffset={0:0.00}DIP", offset);
            if (Math.Abs(offset) > 4.0) ok = false;

            // No label ink may touch the left or right edge of its own control.
            int lb = Clamp(v[7] - 1, bmp.Height - 1), lt = Clamp(v[5], bmp.Height - 1);
            int ll = Clamp(v[4], bmp.Width - 1), lr = Clamp(v[6] - 1, bmp.Width - 1);
            if (Column(lr, lt, lb, bg) || v[6] > bmp.Width || v[7] > bmp.Height)
            {
                ok = false;
                extra += " label-clipped";
            }
            if (ll > tl) { ok = false; extra += " label-overlap"; }
        }
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "{0} Inno checkbox gap {1} dpi={2}: glyph x={3}..{4} y={5}..{6}, label x={7}, gap={8:0.00} DIP (want 6-10){9}",
            ok ? "PASS" : "FAIL", page, dpi, gl, gr, gt, gb, tl, gap, extra));
        return ok;
    }
}
