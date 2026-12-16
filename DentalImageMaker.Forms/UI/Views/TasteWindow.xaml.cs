using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace DentalImageMaker.Forms.UI.Views;

/// <summary>취향 관리 창의 한 줄: 칸 · 선택지와 좋아요(♥) · 직접 생성(✎) 수.</summary>
public sealed record TasteRow(string SlotId, string Key, string Slot, string Name, int Liked, int Manual)
{
    public string Counts => Manual > 0 ? $"♥{Liked} ✎{Manual}" : $"♥{Liked}";
}

/// <summary>
/// 좋아요 · 직접 생성으로 학습된 선택지를 보여 주고, 고른 것을 취향 기록에서 뺀다.
/// 빼는 일은 <c>forget</c> 이 한다(기록을 고치고 저장).
/// </summary>
public partial class TasteWindow
{
    private readonly ObservableCollection<TasteRow> _rows;
    private readonly Action<TasteRow> _forget;

    public TasteWindow(IEnumerable<TasteRow> rows, Action<TasteRow> forget)
    {
        InitializeComponent();
        _rows = new(rows);
        _forget = forget;
        Rows.ItemsSource = _rows;
        Status.Text = _rows.Count == 0 ? "아직 학습된 선택지가 없습니다." : $"학습된 선택지 {_rows.Count}개";
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_CloseButton") is Button close)
            close.Click += (_, _) => Close();
        if (GetTemplateChild("PART_MinimizeButton") is Button min)
            min.Visibility = Visibility.Collapsed;
        if (GetTemplateChild("PART_MaximizeButton") is Button max)
            max.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnForgetClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TasteRow row)
            return;
        _forget(row);
        _rows.Remove(row);
        Status.Text = $"'{row.Name}' 을(를) 취향에서 뺐습니다.";
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
