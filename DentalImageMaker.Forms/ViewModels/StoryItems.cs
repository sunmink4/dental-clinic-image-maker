using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.ViewModels;

/// <summary>연속 장면 창의 한 줄(장면 하나).</summary>
public partial class StorySceneItem : ObservableObject
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public bool Treatment { get; init; }

    /// <summary>팩에 적힌 글. 사용자가 더한 장면이면 null(지울 수 있다).</summary>
    public string? PackText { get; init; }
    public bool IsCustom => PackText is null;

    [ObservableProperty]
    private int _number;

    [ObservableProperty]
    private bool _isOn = true;

    [ObservableProperty]
    private string _text = "";

    /// <summary>구도 · 포즈만 따라 할 그림. 없으면 빈 값.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasComposition))]
    private string _composition = "";

    public bool HasComposition => !string.IsNullOrEmpty(Composition);
}

/// <summary>연속 장면 창의 상태: 기준 그림과 장면 목록.</summary>
public partial class StoryPlan : ObservableObject
{
    private readonly IReadOnlyList<StoryScene> _pack;

    public StoryPlan(IReadOnlyList<StoryScene> pack, IReadOnlyList<StorySceneSetting> saved, string basePath)
    {
        _pack = pack;
        _basePath = basePath;
        Load(saved);
    }

    public ObservableCollection<StorySceneItem> Scenes { get; } = [];

    /// <summary>인물 · 화풍 · 공간을 따를 그림.</summary>
    [ObservableProperty]
    private string _basePath;

    /// <summary>저장한 순서대로 되살리고, 그 뒤 팩에 새로 생긴 장면은 팩의 자리쯤에 끼운다.</summary>
    private void Load(IReadOnlyList<StorySceneSetting> saved)
    {
        Scenes.Clear();
        foreach (var s in saved)
        {
            var pack = _pack.FirstOrDefault(p => p.Key == s.Key);
            if (pack is null && string.IsNullOrWhiteSpace(s.Text))
                continue; // 팩에서 없어진 기본 장면
            Scenes.Add(new StorySceneItem
            {
                Key = s.Key,
                Name = pack?.Name ?? s.Name,
                Treatment = pack?.Treatment ?? false,
                PackText = pack?.Text,
                IsOn = s.IsOn,
                Text = s.Text ?? pack!.Text,
                Composition = File.Exists(s.Composition) ? s.Composition : "",
            });
        }
        for (var i = 0; i < _pack.Count; i++)
        {
            var p = _pack[i];
            if (Scenes.All(s => s.Key != p.Key))
                Scenes.Insert(Math.Min(i, Scenes.Count),
                    new StorySceneItem { Key = p.Key, Name = p.Name, Treatment = p.Treatment, PackText = p.Text, Text = p.Text });
        }
        Renumber();
    }

    public void Reset() => Load([]);

    public void Add(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return;
        var name = text.ReplaceLineEndings(" ");
        Scenes.Add(new StorySceneItem
        {
            Key = "user." + Guid.NewGuid().ToString("N")[..8],
            Name = name.Length > 24 ? name[..24] + "…" : name,
            Text = text,
        });
        Renumber();
    }

    public void Remove(StorySceneItem scene)
    {
        Scenes.Remove(scene);
        Renumber();
    }

    public void Move(StorySceneItem scene, int delta)
    {
        var from = Scenes.IndexOf(scene);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= Scenes.Count)
            return;
        Scenes.Move(from, to);
        Renumber();
    }

    private void Renumber()
    {
        for (var i = 0; i < Scenes.Count; i++)
            Scenes[i].Number = i + 1;
    }

    public List<StorySceneSetting> ToSettings() => Scenes.Select(s => new StorySceneSetting
    {
        Key = s.Key,
        Name = s.Name,
        Text = s.Text == s.PackText ? null : s.Text,
        IsOn = s.IsOn,
        Composition = s.Composition,
    }).ToList();
}
