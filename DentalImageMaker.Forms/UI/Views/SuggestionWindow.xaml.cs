using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DentalImageMaker.Main.Automation;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.UI.Views;

/// <summary>추천 창의 한 줄. 체크한 것만 목록에 더한다.</summary>
public partial class SuggestionRow(SuggestedOption option) : ObservableObject
{
    public SuggestedOption Option { get; } = option;
    public string Name => Option.Name;
    public string Text => Option.Text;
    public Brush Swatch => Option.Hex is null ? Brushes.Transparent : new SolidColorBrush((Color)ColorConverter.ConvertFromString(Option.Hex));
    public Visibility SwatchVisibility => Option.Hex is null ? Visibility.Collapsed : Visibility.Visible;

    [ObservableProperty]
    private bool _isChecked = true;
}

/// <summary>
/// 목록에 더할 만한 선택지를 Gemini 에 묻고 보여 주는 창. 창이 뜨면 바로 묻고, 바람을 적어 다시 물을 수 있다.
/// 고른 것은 <see cref="Picked"/> 로 돌려준다.
/// </summary>
public partial class SuggestionWindow
{
    public delegate Task<GenerationResult> AskFunc(string prompt, IProgress<string> progress, CancellationToken ct);

    private readonly AskFunc _ask;
    private readonly string _label;
    private readonly string _subject;
    private readonly Func<IReadOnlyList<PromptOption>> _existing;
    private readonly bool _withColors;
    private CancellationTokenSource? _cts;

    public SuggestionWindow(AskFunc ask, string label, string subject, Func<IReadOnlyList<PromptOption>> existing, bool withColors)
    {
        InitializeComponent();
        _ask = ask;
        _label = label;
        _subject = subject;
        _existing = existing;
        _withColors = withColors;
        Heading.Text = $"'{label}' 에 더할 만한 선택지";
        Loaded += async (_, _) => await AskAsync();
    }

    public IReadOnlyList<SuggestedOption> Picked { get; private set; } = [];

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

    private async Task AskAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        AskButton.IsEnabled = false;
        AddButton.IsEnabled = false;
        Suggestions.ItemsSource = null;
        try
        {
            var existing = _existing();
            var prompt = OptionSuggestions.BuildPrompt(_label, _subject, existing, _withColors, 8, Wish.Text);
            var result = await _ask(prompt, new Progress<string>(s => Status.Text = "Gemini: " + s), ct);
            if (ct.IsCancellationRequested)
                return;
            if (!result.Success)
            {
                Status.Text = result.Message;
                return;
            }
            var rows = OptionSuggestions.Parse(result.Message, existing.Select(o => o.Name), out var error)
                .Select(o => new SuggestionRow(o)).ToList();
            Suggestions.ItemsSource = rows;
            Status.Text = error ?? $"추천 {rows.Count}개 — 더할 것만 체크해 두고 '고른 것 추가'를 누르세요.";
            UpdateAddButton();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Status.Text = "오류: " + ex.Message;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                AskButton.IsEnabled = true;
        }
    }

    private IEnumerable<SuggestionRow> Rows => Suggestions.ItemsSource as IEnumerable<SuggestionRow> ?? [];

    private void UpdateAddButton() => AddButton.IsEnabled = Rows.Any(r => r.IsChecked);

    private void OnCheckChanged(object sender, RoutedEventArgs e) => UpdateAddButton();

    private async void OnAskClick(object sender, RoutedEventArgs e) => await AskAsync();

    private async void OnWishKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && AskButton.IsEnabled)
            await AskAsync();
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        Picked = Rows.Where(r => r.IsChecked).Select(r => r.Option).ToList();
        DialogResult = true;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel)
            _cts?.Cancel();
    }
}
