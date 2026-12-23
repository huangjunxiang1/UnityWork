using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

internal sealed class Landscape : Control
{
    static SolidColorBrush Paint(string color) => new(Color.Parse(color));
    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var sky = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(.5, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(.5, 1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Color.Parse("#101930"), 0), new(Color.Parse("#23547B"), .44),
                new(Color.Parse("#74C9C6"), .72), new(Color.Parse("#F9D29D"), .94)
            }
        };
        context.DrawRectangle(sky, null, new Rect(Bounds.Size));
        var random = new Random(43);
        var stars = Paint("#ADD5F5FF");
        for (int i = 0; i < 105; i++)
        {
            var r = random.NextDouble() * .9 + .15;
            context.DrawEllipse(stars, null, new Point(random.NextDouble()*w, random.NextDouble()*h*.53), r, r);
        }
        var center = new Point(w*.69, h*.49);
        var light = Paint("#08FFF5D5");
        for (int i = 0; i < 16; i++)
            context.DrawEllipse(light, null, center, 34+i*4, 34+i*4);
        context.DrawEllipse(Paint("#FFF4D7"), null, center, 32, 32);
        var colors = new[] { "#689BA8", "#41738E", "#254B69", "#182F4A", "#101B2D" };
        for (int layer = 0; layer < colors.Length; layer++)
        {
            var ridge = new StreamGeometry();
            using (var path = ridge.Open())
            {
                path.BeginFigure(new Point(0,h), true);
                for (int x = 0; x <= Math.Ceiling(w); x++)
                {
                    var a = x*.019+layer*4.8;
                    var y = .73 + layer*.077 - .54*Math.Abs(x/w-.65) +
                        .084*Math.Sin(a)+.043*Math.Sin(2.9*a)+.016*Math.Cos(7*a)+random.NextDouble()*.014;
                    path.LineTo(new Point(x, Math.Min(1,y)*h));
                }
                path.LineTo(new Point(w,h));
                path.EndFigure(true);
            }
            context.DrawGeometry(Paint(colors[layer]), null, ridge);
        }
    }
}
