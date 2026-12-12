using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DentalImageMaker.Forms.UI.Units;

/// <summary>
/// 가로로 늘어선 목록(결과 줄)에서 마우스 휠을 좌우 스크롤로 바꾼다.
/// 사용: units:HorizontalWheel.IsEnabled="True" (ListBox · ScrollViewer 등 안에 ScrollViewer 가 있는 컨트롤).
/// </summary>
public static class HorizontalWheel
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(HorizontalWheel), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
            return;
        element.PreviewMouseWheel -= OnPreviewMouseWheel;
        if ((bool)e.NewValue)
            element.PreviewMouseWheel += OnPreviewMouseWheel;
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var viewer = sender as ScrollViewer ?? FindScrollViewer((DependencyObject)sender);
        if (viewer is null || viewer.ScrollableWidth <= 0)
            return;
        // 아래로 굴리면 오른쪽으로. 가상화 패널(CanContentScroll)은 오프셋이 항목 단위라 휠 한 칸(120)에 한 장,
        // 아니면 픽셀 단위라 한 칸에 그림 한 장 남짓(약 150px)씩 옮긴다.
        var step = viewer.CanContentScroll ? e.Delta / 120.0 : e.Delta * 1.25;
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - step);
        e.Handled = true;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer)
                return viewer;
            if (FindScrollViewer(child) is { } found)
                return found;
        }
        return null;
    }
}
