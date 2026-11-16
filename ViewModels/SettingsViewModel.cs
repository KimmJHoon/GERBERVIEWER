using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GerberViewer.Models;

namespace GerberViewer.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private static readonly string SettingsPath = Path.Combine(
        AppDomain.CurrentDomain.BaseDirectory, "appsettings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    [ObservableProperty] private string _ascFilePath = "";
    [ObservableProperty] private string _rulesFilePath = "";
    [ObservableProperty] private string _ascStatus = "";
    [ObservableProperty] private string _rulesStatus = "";
    [ObservableProperty] private bool _hasRules;

    public ObservableCollection<RuleEditItem> Rules { get; } = new();

    /// <summary>규칙 또는 ASC가 변경되었을 때 발생</summary>
    public event Action? DataChanged;

    /// <summary>파일 브라우저 요청</summary>
    public event Func<string, string?, Task<string?>>? BrowseFileRequested;

    public DrcRuleSet? LoadedRuleSet { get; set; }
    public AscDesign? LoadedAscDesign { get; set; }

    public SettingsViewModel()
    {
        LoadSettings();
    }

    private void LoadSettings()
    {
        if (File.Exists(SettingsPath))
        {
            try
            {
                var json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings != null)
                {
                    AscFilePath = settings.AscFilePath;
                    RulesFilePath = settings.RulesFilePath;
                }
            }
            catch { /* 설정 파일 손상 시 무시 */ }
        }

        // 저장된 경로에서 자동 로드
        if (!string.IsNullOrEmpty(AscFilePath) && File.Exists(AscFilePath))
            LoadAscFile(AscFilePath);
        if (!string.IsNullOrEmpty(RulesFilePath) && File.Exists(RulesFilePath))
            LoadRulesFile(RulesFilePath);
    }

    private void SaveSettings()
    {
        var settings = new AppSettings
        {
            AscFilePath = AscFilePath,
            RulesFilePath = RulesFilePath
        };
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(SettingsPath, json);
    }

    [RelayCommand]
    private async Task BrowseAsc()
    {
        if (BrowseFileRequested == null) return;
        var path = await BrowseFileRequested("ASC 파일 선택", "ASC Files|*.asc");
        if (!string.IsNullOrEmpty(path))
        {
            AscFilePath = path;
            LoadAscFile(path);
            SaveSettings();
            DataChanged?.Invoke();
        }
    }

    [RelayCommand]
    private async Task BrowseRules()
    {
        if (BrowseFileRequested == null) return;
        var path = await BrowseFileRequested("규칙 JSON 파일 선택", "JSON Files|*.json");
        if (!string.IsNullOrEmpty(path))
        {
            RulesFilePath = path;
            LoadRulesFile(path);
            SaveSettings();
            DataChanged?.Invoke();
        }
    }

    [RelayCommand]
    private async Task CreateNewRules()
    {
        if (BrowseFileRequested == null) return;
        var path = await BrowseFileRequested("새 규칙 파일 저장", "JSON Files|*.json|save");
        if (string.IsNullOrEmpty(path)) return;

        // 기본 규칙 세트 생성
        var defaultRules = CreateDefaultRuleSet();
        var json = JsonSerializer.Serialize(defaultRules, JsonOptions);
        File.WriteAllText(path, json);

        RulesFilePath = path;
        LoadRulesFile(path);
        SaveSettings();
        DataChanged?.Invoke();
    }

    private void LoadAscFile(string path)
    {
        try
        {
            var parser = new Parsing.AscParser();
            LoadedAscDesign = parser.Parse(path);
            AscStatus = $"✓ 부품 {LoadedAscDesign.Components.Count}개, 넷 {LoadedAscDesign.Signals.Count}개";
        }
        catch (Exception ex)
        {
            AscStatus = $"✗ 로드 실패: {ex.Message}";
            LoadedAscDesign = null;
        }
    }

    private void LoadRulesFile(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            LoadedRuleSet = JsonSerializer.Deserialize<DrcRuleSet>(json, JsonOptions);
            if (LoadedRuleSet != null)
            {
                RulesStatus = $"✓ 규칙 {LoadedRuleSet.Rules.Count}개 로드됨";
                RefreshRuleList();
                HasRules = true;
            }
        }
        catch (Exception ex)
        {
            RulesStatus = $"✗ 로드 실패: {ex.Message}";
            LoadedRuleSet = null;
            HasRules = false;
        }
    }

    private void RefreshRuleList()
    {
        Rules.Clear();
        if (LoadedRuleSet == null) return;
        foreach (var r in LoadedRuleSet.Rules)
        {
            Rules.Add(new RuleEditItem
            {
                No = r.No,
                Category = r.Category,
                Description = r.Description,
                RuleType = r.RuleType,
                ParameterText = string.Join(", ", r.Parameters.Select(p => $"{p.Key}={p.Value}")),
                IsEnabled = r.Enabled
            });
        }
    }

    [RelayCommand]
    private void AddRule()
    {
        Rules.Add(new RuleEditItem
        {
            No = $"NEW-{Rules.Count + 1}",
            Category = "PCB",
            Description = "새 규칙",
            RuleType = "BoardEdgeClearance",
            ParameterText = "minDistance=0.5",
            IsEnabled = true
        });
    }

    [RelayCommand]
    private void RemoveRule(RuleEditItem? item)
    {
        if (item != null)
            Rules.Remove(item);
    }

    [RelayCommand]
    private void SaveRules()
    {
        if (string.IsNullOrEmpty(RulesFilePath)) return;

        var ruleSet = new DrcRuleSet();
        foreach (var item in Rules)
        {
            var r = new DrcRule
            {
                No = item.No,
                Category = item.Category,
                Description = item.Description,
                RuleType = item.RuleType,
                Enabled = item.IsEnabled
            };

            // 파라미터 텍스트 파싱: "key1=val1, key2=val2"
            if (!string.IsNullOrWhiteSpace(item.ParameterText))
            {
                foreach (var pair in item.ParameterText.Split(',', StringSplitOptions.TrimEntries))
                {
                    var kv = pair.Split('=', 2);
                    if (kv.Length == 2 && double.TryParse(kv[1].Trim(), out double val))
                        r.Parameters[kv[0].Trim()] = val;
                }
            }

            ruleSet.Rules.Add(r);
        }

        var json = JsonSerializer.Serialize(ruleSet, JsonOptions);
        File.WriteAllText(RulesFilePath, json);

        LoadedRuleSet = ruleSet;
        RulesStatus = $"✓ 규칙 {ruleSet.Rules.Count}개 저장됨";
        DataChanged?.Invoke();
    }

    private static DrcRuleSet CreateDefaultRuleSet()
    {
        return new DrcRuleSet
        {
            Rules = new List<DrcRule>
            {
                new() { No = "7-1", Category = "PCB", Description = "PCB TOP면에 IC의 80% 이상의 부품을 배치 되어 있는가?", RuleType = "TopComponentRatio", Parameters = new() { { "minTopRatio", 0.8 } } },
                new() { No = "7-4", Category = "PCB", Description = "보드 외곽 0.5mm 주위로 Copper CUT-OFF 되어 있는가?", RuleType = "BoardEdgeClearance", Parameters = new() { { "minDistance", 0.5 } } },
                new() { No = "7-13", Category = "PCB", Description = "BGA영역을 제외한 부분의 Via Size는 0.3mm 이상인가?", RuleType = "MinViaSize", Parameters = new() { { "minDiameter", 0.3 } } },
                new() { No = "7-20", Category = "PCB", Description = "배선된 패턴의 굵기가 급격하게 좁아지지 않았는가?", RuleType = "TraceWidthConsistency", Parameters = new() { { "maxWidthChangeRatio", 2.0 }, { "searchRadius", 0.1 } } },
                new() { No = "7-32", Category = "PCB", Description = "고정홀 주변 Clearance 최소 2mm 이상 확보 되었는가?", RuleType = "MountingHoleClearance", Parameters = new() { { "minClearance", 2.0 }, { "mountingHoleMinDia", 2.5 } } },
            }
        };
    }
}

/// <summary>
/// Settings DataGrid에서 편집 가능한 규칙 행
/// </summary>
public partial class RuleEditItem : ObservableObject
{
    [ObservableProperty] private string _no = "";
    [ObservableProperty] private string _category = "PCB";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private string _ruleType = "";
    [ObservableProperty] private string _parameterText = "";
    [ObservableProperty] private bool _isEnabled = true;
}
