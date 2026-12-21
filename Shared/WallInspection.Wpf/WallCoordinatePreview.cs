using System.Text.Json;
using System.Windows;
using Window = System.Windows.Window;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BimWallData.VersionMappers;
using CncStation;
using CncStation.Features;
using CncStation.Features.Grooves;
using CncStation.Features.MepSlots;
using CncStation.MomWallData;
using CncStation.Plcs;
using CncStation.VersionMappers;
using Infrastructure.Maths;
using Station.Localization;
using Station.Wpf.ManualWall;

namespace WallInspection.Wpf;

public sealed class WallCoordinatePreview(BimWallMapperFactory mappers) : IWallCoordinatePreview
{
    private static string L(string key) => LocalizationService.Instance["Coord_" + key];

    internal record Views(MomWall Original, string MomJson, MachiningViews Machining)
    {
        public MomWall Drawing => Machining.Front;
    }

    internal Views Map(string json)
    {
        var mapper = mappers.Resolve(BimDataVersionResolver.ResolveVersion(json));
        if (mapper.UsedFallback) throw new NotSupportedException(mapper.RequestedVersion);
        var model = mapper.Instance.Map(json);
        if (model.Outline is not { Count: >= 3 }) throw new InvalidOperationException(L("Bounds"));
        var mom = JsonSerializer.Serialize(model, SharedJsonOptions.Instance);
        return new(model, mom, MachiningViews.FromMom(mom));
    }

    public string BuildRevisionModel(string json)
    {
        var views = Map(json);
        _ = views.Machining.Generate();
        return views.MomJson;
    }

    public void Show(Window owner, string json)
    {
        var views = Map(json);
        var tabs = new TabControl();
        void Add(string header, MomWall wall, IEnumerable<Feature> features) =>
            tabs.Items.Add(new TabItem { Header = header, Content = Plot(wall, features) });
        Add(L("Original"), views.Original, views.Original.Features);
        Add(L("Drawing"), views.Drawing, views.Drawing.Features);
        Add("PLC D=1 · " + L("Front"), views.Drawing, views.Machining.FrontFeatures);
        Add("PLC D=5 · " + L("Back"), views.Machining.Rear, views.Machining.RearFeatures);
        var commands = views.Machining.Generate();
        var rows = new[] { (L("Front"), commands.FrontGroups), (L("Back"), commands.BackGroups) }
            .SelectMany(face => face.Item2.SelectMany(group => group.Instructions.Select(i =>
                new { Face = face.Item1, group.HandlerName, i.T, i.F, i.D, i.X0, i.Y0, i.Z0, i.X1, i.Y1, i.Z1 })));
        tabs.Items.Add(new TabItem { Header = "PLC · mm", Content = new DataGrid
        {
            ItemsSource = rows.ToArray(), IsReadOnly = true, CanUserSortColumns = false
        } });
        new Window { Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Title = L("Preview") + " · " + views.Original.Id, Width = 1040, Height = 760, Content = tabs }.ShowDialog();
    }

    private static Grid Plot(MomWall wall, IEnumerable<Feature> features)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(205) });
        var canvas = new Canvas { Width = 960, Height = 440, Background = Brushes.WhiteSmoke };
        grid.Children.Add(new Viewbox { Child = canvas });
        var hint = new TextBlock { Text = L("Hint"), Margin = new Thickness(8) };
        Grid.SetRow(hint, 1);
        grid.Children.Add(hint);
        var x0 = wall.Outline.Min(p => p.X);
        var z0 = wall.Outline.Min(p => p.Y);
        var width = wall.Outline.Max(p => p.X) - x0;
        var height = wall.Outline.Max(p => p.Y) - z0;
        if (width <= 0 || height <= 0) throw new InvalidOperationException(L("Bounds"));
        var scale = Math.Min(800 / width, 330 / height);
        Point At(Vec2 p) => new(80 + (p.X - x0) * scale, 380 - (p.Y - z0) * scale);
        void Label(string text, double x, double y)
        {
            var label = new TextBlock { Text = text, FontSize = 15 };
            Canvas.SetLeft(label,x); Canvas.SetTop(label,y); canvas.Children.Add(label);
        }
        Label($"↑ Z   {height:0.###} mm", 16, 12);
        Label($"O ({x0:0.###}, {z0:0.###})", 48, 393);
        Label($"{width:0.###} mm   X →", 725, 393);
        canvas.Children.Add(new Polygon { Points = new PointCollection(wall.Outline.Select(At)),
            Stroke = Brushes.SlateGray, StrokeThickness = 2, Fill = Brushes.White });
        var rows = new List<object>();
        foreach (var f in features)
        {
            bool elevation = f.InitialSide is MachineSide.Top or MachineSide.Bottom;
            var brush = f.InitialSide == MachineSide.Top ? Brushes.RoyalBlue : Brushes.DarkOrange;
            void Segment(Vec2 a, Vec2 b, float size)
            {
                if (!elevation) return;
                var start = At(a); var end = At(b);
                canvas.Children.Add(new Line { X1=start.X,Y1=start.Y,X2=end.X,Y2=end.Y,
                    Stroke=brush, Opacity=0.7, StrokeThickness=Math.Max(1, size*scale), ToolTip=f.Id });
            }
            static string XY(Vec2 p) => $"{p.X:0.###}, {p.Y:0.###}";
            var endPoint = "";
            var size = "";
            var tool = "";
            var origin = f.LocalPos;
            switch (f)
            {
                case Pocket box when elevation:
                    var low = new Vec2(origin.X - box.Length/2, origin.Y - box.Width/2);
                    var corner = At(new Vec2(low.X, low.Y + box.Width));
                    var rect = new Rectangle { Width=box.Length*scale, Height=box.Width*scale,
                        Stroke=brush, StrokeThickness=2, ToolTip=f.Id };
                    Canvas.SetLeft(rect,corner.X); Canvas.SetTop(rect,corner.Y); canvas.Children.Add(rect);
                    size = $"{box.Length} × {box.Width}";
                    if (box.PocketType == PocketType.SwitchBox) tool = XY(low);
                    break;
                case Groove g:
                    origin = g.StartPt; endPoint = XY(g.EndPt);
                    size = (g.LeftWidth + g.RightWidth).ToString("0.###");
                    Segment(origin,g.EndPt,g.LeftWidth + g.RightWidth);
                    break;
                case RebarSlot rod:
                    endPoint = XY(rod.EndPos); size = $"Ø{rod.Diameter}";
                    Segment(origin,rod.EndPos,rod.Diameter);
                    break;
                case MepSlot slot when slot.Segments.Count > 0:
                    origin = slot.Segments[0].StartPoint;
                    endPoint = XY(slot.Segments[^1].EndPoint);
                    size = slot.Width.ToString("0.###");
                    foreach (var s in slot.Segments)
                    {
                        var w = s.OverrideWidth ?? slot.Width;
                        if (s is not CncStation.Features.MepSlots.ArcSegment arc)
                        { Segment(s.StartPoint,s.EndPoint,w); continue; }
                        var previous = s.StartPoint;
                        for (int i=1;i<=24;i++)
                        {
                            var angle = arc.StartAngle + (arc.IsClockwise ? -1 : 1)*arc.SweepAngle*i/24;
                            var next = arc.Center + new Vec2(MathF.Cos(angle)*arc.Radius,MathF.Sin(angle)*arc.Radius);
                            Segment(previous,next,w); previous=next;
                        }
                    }
                    break;
                case Hole hole:
                    size = $"Ø{hole.Radius*2}";
                    break;
            }
            if (elevation)
            {
                var pos = At(origin);
                var dot = new Ellipse { Width=6, Height=6, Fill=brush, ToolTip=f.Id+" · "+XY(origin) };
                Canvas.SetLeft(dot,pos.X-3); Canvas.SetTop(dot,pos.Y-3); canvas.Children.Add(dot);
            }
            rows.Add(new { f.Id, f.InitialSide, Axes = elevation ? "X / Z" :
                f.InitialSide is MachineSide.Left or MachineSide.Right ? "T / Z" : "X / T",
                CenterOrStart=XY(origin), End=endPoint, Size=size, f.Depth, BoxToolStart=tool });
        }
        var table = new DataGrid { IsReadOnly=true, AutoGenerateColumns=true, ItemsSource=rows };
        Grid.SetRow(table,2); grid.Children.Add(table);
        return grid;
    }
}
