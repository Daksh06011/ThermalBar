using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ThermalBar.Services;

public sealed class FluentDarkMenuRenderer : ToolStripProfessionalRenderer
{
    private static readonly Color BgColor = Color.FromArgb(255, 22, 28, 40);
    private static readonly Color BorderColor = Color.FromArgb(255, 52, 65, 88);
    private static readonly Color HoverBg = Color.FromArgb(255, 42, 54, 76);
    private static readonly Color SepColor = Color.FromArgb(255, 46, 58, 80);
    private static readonly Color TextColor = Color.FromArgb(255, 238, 244, 252);
    private static readonly Color CheckBg = Color.FromArgb(255, 16, 185, 129);

    public FluentDarkMenuRenderer() : base(new DarkColorTable()) { }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(BgColor);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var p = new Pen(BorderColor, 1f);
        var r = e.AffectedBounds;
        e.Graphics.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var r = new Rectangle(4, 2, e.Item.Width - 8, e.Item.Height - 4);
        if (e.Item.Selected)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(HoverBg);
            e.Graphics.FillRectangle(b, r);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = TextColor;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var p = new Pen(SepColor, 1f);
        e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(e.ImageRectangle.X + 2, e.ImageRectangle.Y + 3, 12, 12);
        using var b = new SolidBrush(CheckBg);
        e.Graphics.FillEllipse(b, r);
        using var p = new Pen(Color.FromArgb(255, 12, 18, 28), 1.8f);
        e.Graphics.DrawLines(p, new[]
        {
            new Point(r.X + 3, r.Y + 6),
            new Point(r.X + 5, r.Y + 9),
            new Point(r.X + 9, r.Y + 4)
        });
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Color.FromArgb(255, 160, 178, 204);
        base.OnRenderArrow(e);
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => BgColor;
        public override Color MenuBorder => BorderColor;
        public override Color ImageMarginGradientBegin => BgColor;
        public override Color ImageMarginGradientMiddle => BgColor;
        public override Color ImageMarginGradientEnd => BgColor;
        public override Color MenuItemBorder => HoverBg;
        public override Color MenuItemSelected => HoverBg;
    }
}
