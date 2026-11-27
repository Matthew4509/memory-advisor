using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MemoryAdvisor
{
    static class Icons
    {
        static Bitmap Make(Action<Graphics> draw, int size = 16)
        {
            var b = new Bitmap(size, size);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (size != 16) g.ScaleTransform(size / 16f, size / 16f);
                draw(g);
            }
            return b;
        }

        static void DrawRam(Graphics g)
        {
            g.FillRectangle(Brushes.ForestGreen, 1, 4, 14, 7);
            for (int x = 2; x < 15; x += 2) g.FillRectangle(Brushes.Gold, x, 11, 1, 3);
            for (int x = 3; x < 14; x += 4) g.FillRectangle(Brushes.Black, x, 6, 2, 3);
        }

        public static Bitmap Ram() => Make(DrawRam);

        public static Bitmap Refresh() => Make(g =>
        {
            using (var p = new Pen(Color.SteelBlue, 2)) g.DrawArc(p, 3, 3, 10, 10, 40, 280);
            g.FillPolygon(Brushes.SteelBlue, new[] { new PointF(11, 1), new PointF(15, 5), new PointF(10, 6) });
        });

        public static Bitmap Page() => Make(g =>
        {
            g.FillRectangle(Brushes.White, 3, 1, 10, 14);
            g.DrawRectangle(Pens.Gray, 3, 1, 10, 14);
            for (int y = 4; y < 14; y += 3) g.DrawLine(Pens.SteelBlue, 5, y, 11, y);
        });

        public static Bitmap Gauge() => Make(g =>
        {
            using (var p = new Pen(Color.DimGray, 2)) g.DrawArc(p, 1, 3, 14, 14, 180, 180);
            using (var p = new Pen(Color.OrangeRed, 2)) g.DrawLine(p, 8, 10, 12, 5);
            g.FillEllipse(Brushes.DimGray, 6, 8, 4, 4);
        });

        public static Bitmap Flame() => Make(g =>
        {
            g.FillEllipse(Brushes.OrangeRed, 3, 6, 10, 9);
            g.FillPolygon(Brushes.OrangeRed, new[] { new PointF(4, 9), new PointF(8, 0), new PointF(12, 9) });
            g.FillEllipse(Brushes.Gold, 5, 9, 6, 6);
        });

        public static Bitmap Undo() => Make(g =>
        {
            using (var p = new Pen(Color.DarkOrange, 2)) g.DrawArc(p, 3, 4, 10, 9, 270, 220);
            g.FillPolygon(Brushes.DarkOrange, new[] { new PointF(2, 4), new PointF(8, 0), new PointF(8, 8) });
        });

        public static Bitmap Shield()
        {
            var b = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawIcon(new Icon(SystemIcons.Shield, 16, 16), new Rectangle(0, 0, 16, 16)); }
            return b;
        }

        // One icon for the whole run, so no icon handle is leaked per window.
        static Icon app;
        public static Icon App() => app ?? (app = Icon.FromHandle(Make(DrawRam, 32).GetHicon()));
    }
}
