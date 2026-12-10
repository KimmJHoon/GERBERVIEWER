using System.Text.Json.Serialization;
using SkiaSharp;

namespace GerberViewer.Models;

/// <summary>
/// JSON 파일에서 로드되는 규칙 세트
/// </summary>
public class DrcRuleSet
{
    [JsonPropertyName("rules")]
    public List<DrcRule> Rules { get; set; } = new();
}

/// <summary>
/// 개별 DRC 규칙 정의
/// </summary>
public class DrcRule
{
    [JsonPropertyName("no")]
    public string No { get; set; } = "";

    [JsonPropertyName("category")]
    public string Category { get; set; } = "PCB";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("ruleType")]
    public string RuleType { get; set; } = "";

    [JsonPropertyName("parameters")]
    public Dictionary<string, double> Parameters { get; set; } = new();

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// DRC 검사 결과
/// </summary>
public class DrcResult
{
    public string RuleNo { get; set; } = "";
    public string Description { get; set; } = "";
    public DrcVerdict Verdict { get; set; } = DrcVerdict.NA;
    public string ReviewComment { get; set; } = "";

    /// <summary>위반 지점들의 좌표 (캡처용)</summary>
    public List<DrcViolation> Violations { get; set; } = new();
}

/// <summary>
/// 개별 위반 지점
/// </summary>
public class DrcViolation
{
    public float X { get; set; }
    public float Y { get; set; }
    public string Detail { get; set; } = "";

    /// <summary>위반 영역 바운딩 박스 (캡처 범위)</summary>
    public SKRect? Region { get; set; }
}

public enum DrcVerdict
{
    Y,   // 통과 (적합)
    N,   // 미통과 (부적합)
    NA   // 해당 없음
}

/// <summary>
/// DRC 실행 시 전달되는 컨텍스트
/// </summary>
public class DrcContext
{
    public List<GerberLayer> Layers { get; set; } = new();
    public AscDesign? AscData { get; set; }

    // 편의 접근자
    public GerberLayer? BoardOutline => Layers.FirstOrDefault(l => l.LayerType == LayerType.BoardOutline);
    public IEnumerable<GerberLayer> CopperLayers => Layers.Where(l =>
        l.LayerType is LayerType.TopCopper or LayerType.InnerCopper or LayerType.BottomCopper);
    public GerberLayer? DrillLayer => Layers.FirstOrDefault(l => l.LayerType == LayerType.Drill);
    public GerberLayer? TopSilkscreen => Layers.FirstOrDefault(l => l.LayerType == LayerType.TopSilkscreen);
    public GerberLayer? BottomSilkscreen => Layers.FirstOrDefault(l => l.LayerType == LayerType.BottomSilkscreen);

    private SKRect? _boardBounds;
    private bool _boardBoundsResolved;

    /// <summary>
    /// 실제 보드 외곽의 범위. 외곽 레이어에 홀 표·치수선·타이틀 블록이 같이
    /// 들어 있어도 보드 외곽선만 골라냅니다. 찾지 못하면 외곽 레이어 전체
    /// 범위로 대신하고 <see cref="BoardBoundsDetected"/>가 false가 됩니다.
    /// </summary>
    public SKRect? BoardBounds
    {
        get
        {
            if (!_boardBoundsResolved)
            {
                _boardBoundsResolved = true;
                var found = GerberViewer.Drc.BoardOutlineFinder.Find(BoardOutline, DrillLayer);
                _boardBoundsDetected = found.HasValue;
                _boardBounds = found;
                if (!found.HasValue && BoardOutline != null && !BoardOutline.Bounds.IsEmpty)
                    _boardBounds = BoardOutline.Bounds;
            }
            return _boardBounds;
        }
    }

    private bool _boardBoundsDetected;

    /// <summary>실제 보드 외곽선을 가려냈으면 true.</summary>
    public bool BoardBoundsDetected
    {
        get
        {
            _ = BoardBounds; // 아직 찾지 않았으면 먼저 찾음
            return _boardBoundsDetected;
        }
    }

    /// <summary>
    /// ASC 좌표를 Gerber 좌표로 변환하여 정렬합니다.
    /// 고정홀(HOLE 패키지)과 드릴 큰 홀을 매칭하여 오프셋을 자동 계산합니다.
    /// </summary>
    public void AlignAscToGerber()
    {
        if (AscData == null || AscData.IsAligned) return;

        var drillLayer = DrillLayer;
        if (drillLayer == null) return;

        // ASC에서 고정홀 부품(HOLE 패키지) 찾기
        var ascHoles = AscData.Components
            .Where(c => c.PackageName.ToUpperInvariant().Contains("HOLE") ||
                        c.PackageName.ToUpperInvariant().Contains("/TH"))
            .OrderBy(c => c.X).ThenBy(c => c.Y)
            .ToList();

        // Gerber 드릴에서 가장 큰 홀 찾기
        var drillHoles = drillLayer.Primitives
            .OfType<DrillHolePrimitive>()
            .ToList();

        if (drillHoles.Count == 0) return;

        float maxDia = drillHoles.Max(h => h.Diameter);
        var gerberHoles = drillHoles
            .Where(h => h.Diameter >= maxDia - 0.1f)
            .OrderBy(h => h.Center.X).ThenBy(h => h.Center.Y)
            .ToList();

        if (ascHoles.Count == 0 || gerberHoles.Count == 0) return;

        // 매칭: ASC 홀 개수와 Gerber 홀 개수가 같으면 순서대로 매칭
        // 다르면 첫번째 홀끼리 매칭
        double offsetX, offsetY;
        if (ascHoles.Count == gerberHoles.Count)
        {
            // 모든 홀 쌍의 평균 오프셋
            double sumDx = 0, sumDy = 0;
            for (int i = 0; i < ascHoles.Count; i++)
            {
                sumDx += gerberHoles[i].Center.X - ascHoles[i].X;
                sumDy += gerberHoles[i].Center.Y - ascHoles[i].Y;
            }
            offsetX = sumDx / ascHoles.Count;
            offsetY = sumDy / ascHoles.Count;
        }
        else
        {
            // 첫번째 홀 매칭
            offsetX = gerberHoles[0].Center.X - ascHoles[0].X;
            offsetY = gerberHoles[0].Center.Y - ascHoles[0].Y;
        }

        // 모든 ASC 부품 좌표에 오프셋 적용
        foreach (var comp in AscData.Components)
        {
            comp.X += offsetX;
            comp.Y += offsetY;
        }

        AscData.OffsetX = offsetX;
        AscData.OffsetY = offsetY;
        AscData.IsAligned = true;
    }
}

/// <summary>
/// 앱 설정 (appsettings.json)
/// </summary>
public class AppSettings
{
    [JsonPropertyName("ascFilePath")]
    public string AscFilePath { get; set; } = "";

    [JsonPropertyName("rulesFilePath")]
    public string RulesFilePath { get; set; } = "";
}
