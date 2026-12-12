using System.Windows;
using System.Windows.Media;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms;

/// <summary>
/// 색만 다른 선택지(가운 색상 · 스크럽 색상 · 위생사 복장 · 체어 시트 색)는 예제 그림 대신 색 견본을 보여 준다.
/// 색은 공용 팔레트(<see cref="ColorPalette"/>)에서 온다. 예제 그림이 있으면 그쪽이 먼저다(<see cref="ExampleStore.Load"/>).
/// </summary>
public static class ColorSwatch
{
    private static readonly Dictionary<string, ImageSource> Cache = new();

    /// <summary>목록을 편집해 색이 바뀌었을 수 있을 때 비운다.</summary>
    public static void ClearCache() => Cache.Clear();

    /// <summary>색 견본 그림. 색이 정해진 선택지가 아니면 null.</summary>
    public static ImageSource? Get(string key)
    {
        if (!PromptLibrary.SwatchHexes.TryGetValue(key, out var hex))
            return null;
        if (Cache.TryGetValue(key, out var cached))
            return cached;

        var color = (Color)ColorConverter.ConvertFromString(hex);
        var group = new DrawingGroup();
        // 칸이 UniformToFill 로 그리므로 정사각형 하나를 꽉 채운다. 아래쪽을 살짝 어둡게 해 천 같은 느낌만 준다.
        var fill = new LinearGradientBrush(color, Shade(color, 0.86), new Point(0, 0), new Point(0, 1));
        group.Children.Add(new GeometryDrawing(fill, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
        // 흰색 · 아이보리처럼 밝은 색은 테두리가 없으면 바탕과 구분이 안 된다.
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), 2);
        group.Children.Add(new GeometryDrawing(null, edge, new RectangleGeometry(new Rect(1, 1, 98, 98))));
        group.Freeze();

        var image = new DrawingImage(group);
        image.Freeze();
        Cache[key] = image;
        return image;
    }

    private static Color Shade(Color c, double f) =>
        Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
}
