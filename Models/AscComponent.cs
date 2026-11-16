namespace GerberViewer.Models;

/// <summary>
/// PADS VX ASC 파일에서 파싱한 전체 설계 데이터
/// </summary>
public class AscDesign
{
    public bool IsMetric { get; set; } = true;
    public int MaxLayer { get; set; }
    public List<AscComponent> Components { get; set; } = new();

    /// <summary>ASC→Gerber 좌표 오프셋 (Gerber = ASC + Offset)</summary>
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public bool IsAligned { get; set; }
    public List<AscSignal> Signals { get; set; } = new();
}

/// <summary>
/// PADS ASC *PART* 섹션의 부품 배치 정보
/// 예: BD1  4532L  274050000  23700000  270.000  U  N  0  -1  0  -1  2
/// </summary>
public class AscComponent
{
    /// <summary>Reference designator (예: C1, R5, U1)</summary>
    public string RefDes { get; set; } = "";

    /// <summary>Package/footprint 이름 (예: 1608C, 4532L, QFP100)</summary>
    public string PackageName { get; set; } = "";

    /// <summary>X 좌표 (mm)</summary>
    public double X { get; set; }

    /// <summary>Y 좌표 (mm)</summary>
    public double Y { get; set; }

    /// <summary>회전 각도 (도)</summary>
    public double Orientation { get; set; }

    /// <summary>실장면 - Top(U) 또는 Bottom(D)</summary>
    public ComponentSide Side { get; set; } = ComponentSide.Top;

    /// <summary>미러 여부</summary>
    public bool IsMirrored { get; set; }

    /// <summary>부품 종류 접두사 (C=캡, R=저항, U=IC, BD=비드 등)</summary>
    public string ComponentPrefix => GetPrefix(RefDes);

    private static string GetPrefix(string refDes)
    {
        int i = 0;
        while (i < refDes.Length && !char.IsDigit(refDes[i]))
            i++;
        return refDes[..i];
    }
}

public enum ComponentSide
{
    Top,
    Bottom
}

/// <summary>
/// PADS ASC *SIGNAL* 섹션의 넷 정보
/// </summary>
public class AscSignal
{
    /// <summary>넷 이름 (예: GND, 24V, MOTOR_PWM0)</summary>
    public string Name { get; set; } = "";

    /// <summary>연결된 핀 목록</summary>
    public List<AscPinRef> Pins { get; set; } = new();
}

/// <summary>
/// 넷에 연결된 핀 참조
/// </summary>
public class AscPinRef
{
    public string RefDes { get; set; } = "";
    public string PinNumber { get; set; } = "";
}
