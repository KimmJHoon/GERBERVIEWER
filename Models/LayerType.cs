namespace GerberViewer.Models;

public enum LayerType
{
    TopCopper,
    InnerCopper,
    BottomCopper,
    TopSoldermask,
    BottomSoldermask,
    TopSilkscreen,
    BottomSilkscreen,
    BoardOutline,
    Drill,
    Other
}

public enum LayerGroup
{
    Top,
    Inner,
    Bottom,
    Mechanical,
    Other
}
