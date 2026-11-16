using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GerberViewer.Drc;
using GerberViewer.Models;
using GerberViewer.Rendering;
using SkiaSharp;

namespace GerberViewer.ViewModels;

public partial class ChecklistViewModel : ViewModelBase
{
    private readonly DrcEngine _engine = new();

    [ObservableProperty] private bool _isReady;
    [ObservableProperty] private string _statusMessage = "Gerber, ASC, JSON 파일을 모두 로드해주세요";
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private double _progressPercent;

    public ObservableCollection<ChecklistItem> Items { get; } = new();

    /// <summary>캡처 클릭 시: 전체 위반 좌표 리스트를 전달</summary>
    public event Action<List<SKPoint>>? ShowMarkers;

    public void UpdateReadiness(bool hasGerber, bool hasAsc, bool hasRules)
    {
        IsReady = hasGerber && hasRules;

        if (!hasGerber)
            StatusMessage = "Gerber 파일을 로드해주세요 (Gerber Viewer 탭에서 드래그&드롭)";
        else if (!hasRules)
            StatusMessage = "Settings 탭에서 규칙 JSON 파일을 지정해주세요";
        else if (!hasAsc)
            StatusMessage = "준비됨 (ASC 없음 - 부품 관련 규칙은 N/A로 표시됩니다)";
        else
            StatusMessage = "준비됨 - DRC 검사를 실행하세요";
    }

    private Func<DrcContext>? _contextFactory;
    public void SetContextFactory(Func<DrcContext> factory) => _contextFactory = factory;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RunDrc()
    {
        if (!IsReady || _contextFactory == null) return;

        IsRunning = true;
        Items.Clear();
        ProgressText = "검사 준비 중...";
        ProgressPercent = 0;
        StatusMessage = "DRC 검사 진행 중...";

        try
        {
            var context = _contextFactory();
            var settingsVm = _settingsRef;
            if (settingsVm?.LoadedRuleSet == null)
            {
                StatusMessage = "규칙 파일이 로드되지 않았습니다";
                return;
            }

            var ruleSet = settingsVm.LoadedRuleSet;
            int total = ruleSet.Rules.Count;
            int done = 0;

            await Task.Run(() =>
            {
                foreach (var rule in ruleSet.Rules)
                {
                    done++;
                    int d = done, t = total;
                    var desc = rule.Description.Length > 30 ? rule.Description[..30] + "..." : rule.Description;
                    Dispatcher.UIThread.Post(() =>
                    {
                        ProgressPercent = (double)d / t * 100;
                        ProgressText = $"검사 중... ({d}/{t}) {rule.No}: {desc}";
                    });

                    DrcResult result;
                    if (!rule.Enabled)
                    {
                        result = new DrcResult
                        {
                            RuleNo = rule.No,
                            Description = rule.Description,
                            Verdict = DrcVerdict.NA,
                            ReviewComment = "규칙 비활성화됨"
                        };
                    }
                    else
                    {
                        result = _engine.RunSingle(context, rule);
                    }

                    // 캡처: 위반이 있으면 첫번째 위반 위치, 없으면 보드 전체
                    var firstV = result.Violations.FirstOrDefault();
                    Bitmap? capture = null;
                    if (firstV != null)
                    {
                        capture = ViolationCapture.CaptureRegion(
                            context.Layers, firstV.X, firstV.Y, 8f);
                    }
                    else
                    {
                        // 통과한 규칙: 보드 전체 캡처
                        capture = ViolationCapture.CaptureBoard(context.Layers);
                    }

                    // 위반 좌표 리스트 저장
                    var points = result.Violations
                        .Select(v => new SKPoint(v.X, v.Y))
                        .ToList();

                    var item = new ChecklistItem
                    {
                        No = result.RuleNo,
                        Description = result.Description,
                        Verdict = result.Verdict,
                        VerdictText = result.Verdict.ToString(),
                        ReviewComment = result.ReviewComment,
                        ViolationCount = result.Violations.Count,
                        CaptureImage = capture,
                        MarkerPoints = points
                    };

                    Dispatcher.UIThread.Post(() => Items.Add(item));
                }
            });

            int yCount = Items.Count(i => i.Verdict == DrcVerdict.Y);
            int nCount = Items.Count(i => i.Verdict == DrcVerdict.N);
            int naCount = Items.Count(i => i.Verdict == DrcVerdict.NA);
            StatusMessage = $"검사 완료: Y={yCount}, N={nCount}, N/A={naCount}";
            ProgressText = "";
        }
        catch (Exception ex)
        {
            StatusMessage = $"검사 오류: {ex.Message}";
            ProgressText = "";
        }
        finally
        {
            IsRunning = false;
        }
    }

    [RelayCommand]
    private void GoToViolation(ChecklistItem? item)
    {
        if (item == null) return;
        ShowMarkers?.Invoke(item.MarkerPoints);
    }

    private SettingsViewModel? _settingsRef;
    public void SetSettingsRef(SettingsViewModel settings) => _settingsRef = settings;
}

public partial class ChecklistItem : ObservableObject
{
    [ObservableProperty] private string _no = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private DrcVerdict _verdict;
    [ObservableProperty] private string _verdictText = "";
    [ObservableProperty] private string _reviewComment = "";
    [ObservableProperty] private int _violationCount;

    public Bitmap? CaptureImage { get; set; }
    public bool HasCapture => CaptureImage != null;

    /// <summary>이 규칙의 모든 위반/검사 좌표</summary>
    public List<SKPoint> MarkerPoints { get; set; } = new();

    public string VerdictColor => Verdict switch
    {
        DrcVerdict.Y => "#4CAF50",
        DrcVerdict.N => "#F44336",
        _ => "#888888"
    };
}
