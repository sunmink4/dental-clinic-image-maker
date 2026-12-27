using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DentalImageMaker.Forms.ViewModels;
using Microsoft.Win32;

namespace DentalImageMaker.Forms.UI.Views;

/// <summary>연속 장면 창: 기준 그림과 만들 장면(순서 · 글 · 구도 그림)을 정한다. '만들기'면 DialogResult 가 true.</summary>
public partial class StoryWindow
{
    private readonly StoryPlan _plan;
    private readonly Func<List<string>> _readClipboard;

    public StoryWindow(StoryPlan plan, Func<List<string>> readClipboard)
    {
        InitializeComponent();
        _plan = plan;
        _readClipboard = readClipboard;
        DataContext = plan;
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

    private static StorySceneItem Scene(object sender) => (StorySceneItem)((FrameworkElement)sender).DataContext;

    private void OnPickBaseClick(object sender, RoutedEventArgs e) => _plan.BasePath = PickImage("기준 그림") ?? _plan.BasePath;

    private void OnPasteBaseClick(object sender, RoutedEventArgs e) => _plan.BasePath = PasteImage() ?? _plan.BasePath;

    private void OnPickCompositionClick(object sender, RoutedEventArgs e)
    {
        var scene = Scene(sender);
        scene.Composition = PickImage($"구도 그림 — {scene.Name}") ?? scene.Composition;
    }

    private void OnPasteCompositionClick(object sender, RoutedEventArgs e)
    {
        var scene = Scene(sender);
        scene.Composition = PasteImage() ?? scene.Composition;
    }

    private void OnClearCompositionClick(object sender, RoutedEventArgs e) => Scene(sender).Composition = "";

    private void OnUpClick(object sender, RoutedEventArgs e) => _plan.Move(Scene(sender), -1);

    private void OnDownClick(object sender, RoutedEventArgs e) => _plan.Move(Scene(sender), 1);

    private void OnRemoveClick(object sender, RoutedEventArgs e) => _plan.Remove(Scene(sender));

    private void OnAllOnClick(object sender, RoutedEventArgs e) => SetAll(true);

    private void OnAllOffClick(object sender, RoutedEventArgs e) => SetAll(false);

    private void SetAll(bool on)
    {
        foreach (var scene in _plan.Scenes)
            scene.IsOn = on;
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "순서 · 고친 글 · 구도 그림 · 추가한 장면을 모두 기본값으로 돌릴까요?", Title,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            _plan.Reset();
    }

    private void OnAddClick(object sender, RoutedEventArgs e) => AddScene();

    private void OnNewSceneKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        AddScene();
        e.Handled = true;
    }

    private void AddScene()
    {
        if (string.IsNullOrWhiteSpace(NewScene.Text))
            return;
        _plan.Add(NewScene.Text);
        NewScene.Clear();
        List.ScrollToEnd();
    }

    private void OnMakeClick(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(_plan.BasePath))
            Status.Text = "기준 그림을 골라 주세요.";
        else if (!_plan.Scenes.Any(s => s.IsOn && !string.IsNullOrWhiteSpace(s.Text)))
            Status.Text = "만들 장면을 하나 이상 켜 주세요.";
        else
            DialogResult = true;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private string? PickImage(string title)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = "이미지|*.png;*.jpg;*.jpeg;*.webp" };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string? PasteImage()
    {
        try
        {
            var path = _readClipboard().FirstOrDefault();
            Status.Text = path is null ? "클립보드에 그림이 없습니다." : "";
            return path;
        }
        catch (Exception ex)
        {
            Status.Text = "클립보드를 읽지 못했습니다: " + ex.Message; // 다른 프로그램이 잡고 있을 수 있다.
            return null;
        }
    }
}
