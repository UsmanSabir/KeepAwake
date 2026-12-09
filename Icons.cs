using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace KeepAwake;

/// <summary>Tray icons drawn at runtime, so the app ships as a single exe with no assets.</summary>
internal static class Icons
{
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    public static Icon For(AwakeMode mode) => mode switch
    {
        AwakeMode.KeepUnlocked => Draw(Color.FromArgb(46, 160, 67), eyeOpen: true),   // green
        AwakeMode.KeepAwake    => Draw(Color.FromArgb(230, 150, 20), eyeOpen: true),  // amber
        _                      => Draw(Color.FromArgb(120, 120, 120), eyeOpen: false), // gray
    };

    private static Icon Draw(Color fill, bool eyeOpen)
    {
        int size = SystemInformation.SmallIconSize.Width * 2; // draw at 2x, Windows scales down cleanly
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = size;
            using var bg = new SolidBrush(fill);
            g.FillEllipse(bg, 1, 1, s - 2, s - 2);

            using var white = new SolidBrush(Color.White);
            using var pen = new Pen(Color.White, s * 0.09f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var eye = new RectangleF(s * 0.18f, s * 0.32f, s * 0.64f, s * 0.36f);

            if (eyeOpen)
            {
                using var path = new GraphicsPath();
                path.AddArc(eye.X, eye.Y, eye.Width, eye.Height * 2, 200, 140);
                path.AddArc(eye.X, eye.Y - eye.Height, eye.Width, eye.Height * 2, 20, 140);
                path.CloseFigure();
                g.FillPath(white, path);
                float r = s * 0.13f;
                using var pupil = new SolidBrush(fill);
                g.FillEllipse(pupil, s / 2 - r, s / 2 - r, r * 2, r * 2);
            }
            else
            {
                // closed eye: a downward arc with lashes
                g.DrawArc(pen, eye.X, eye.Y - eye.Height * 0.6f, eye.Width, eye.Height * 1.6f, 20, 140);
                float y = s * 0.62f;
                g.DrawLine(pen, s * 0.32f, y + s * 0.06f, s * 0.27f, y + s * 0.16f);
                g.DrawLine(pen, s * 0.50f, y + s * 0.10f, s * 0.50f, y + s * 0.21f);
                g.DrawLine(pen, s * 0.68f, y + s * 0.06f, s * 0.73f, y + s * 0.16f);
            }
        }

        IntPtr h = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(h).Clone(); }
        finally { DestroyIcon(h); }
    }
}
