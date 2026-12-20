using System.Windows;
using System.Windows.Controls;

namespace DentalImageMaker.Forms.UI.Views;

/// <summary>결과 그림 하나를 만든 프롬프트를 보여 주고 복사하게 한다(결과 칸 오른쪽 클릭 → 프롬프트 보기).</summary>
public partial class PromptWindow
{
    private readonly string _prompt;

    public PromptWindow(string fileName, string prompt)
    {
        InitializeComponent();
        _prompt = prompt;
        FileName.Text = fileName;
        if (string.IsNullOrWhiteSpace(prompt))
        {
            PromptText.Text = "이 그림의 프롬프트가 저장되어 있지 않습니다(이 기능 이전에 만든 그림).";
            CopyButton.IsEnabled = false;
        }
        else
            PromptText.Text = prompt;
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

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_prompt);
            Status.Text = "프롬프트를 복사했습니다.";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Status.Text = "클립보드를 다른 프로그램이 쓰고 있어 복사하지 못했습니다. 다시 눌러 보세요.";
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
