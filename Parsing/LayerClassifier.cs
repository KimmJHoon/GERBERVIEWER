using System.Text.RegularExpressions;
using GerberViewer.Models;

namespace GerberViewer.Parsing;

/// <summary>
/// Classifies Gerber/Drill files into layer types based on PADS VX naming conventions.
/// Returns classification result with display name and layer number.
/// </summary>
public static class LayerClassifier
{
    // Pattern → (LayerType, display name format)
    // {0} will be replaced with the layer number extracted from the filename
    private static readonly (string Pattern, LayerType Type, string DisplayName)[] FileNameRules =
    {
        (@"^art001",    LayerType.TopCopper,        "Copper"),
        (@"^art002",    LayerType.InnerCopper,      "Copper (L2)"),
        (@"^art003",    LayerType.InnerCopper,      "Copper (L3)"),
        (@"^art004",    LayerType.BottomCopper,     "Copper"),
        (@"^art0(\d{2})", LayerType.InnerCopper,    "Copper (L{0})"),
        (@"^sm001",     LayerType.TopSoldermask,    "Soldermask"),
        (@"^sm004",     LayerType.BottomSoldermask, "Soldermask"),
        (@"^sst",       LayerType.TopSilkscreen,    "Silkscreen"),
        (@"^ssb",       LayerType.BottomSilkscreen, "Silkscreen"),
        (@"^dd",        LayerType.BoardOutline,     "Outline"),
        (@"\.drl$",     LayerType.Drill,            "Drill"),
    };

    private static readonly string[] IgnoredExtensions = { ".rep", ".lst", ".log", ".txt" };

    public record ClassifyResult(LayerType Type, string DisplayName);

    /// <summary>
    /// Classify a file by its name. Returns null if the file should be ignored.
    /// </summary>
    public static ClassifyResult? Classify(string fileName)
    {
        var lower = fileName.ToLowerInvariant();

        foreach (var ext in IgnoredExtensions)
        {
            if (lower.EndsWith(ext))
                return null;
        }

        foreach (var (pattern, type, nameFormat) in FileNameRules)
        {
            var match = Regex.Match(lower, pattern);
            if (match.Success)
            {
                var displayName = nameFormat;

                // For extended inner layers, extract layer number
                if (nameFormat.Contains("{0}") && match.Groups.Count > 1)
                {
                    var layerNum = int.Parse(match.Groups[1].Value);
                    displayName = string.Format(nameFormat, layerNum);
                }

                return new ClassifyResult(type, displayName);
            }
        }

        // Common Gerber extensions but unknown type
        if (lower.EndsWith(".pho") || lower.EndsWith(".gbr") || lower.EndsWith(".ger"))
            return new ClassifyResult(LayerType.Other, Path.GetFileNameWithoutExtension(fileName));

        return null;
    }

    /// <summary>
    /// Assign display order based on layer type.
    /// </summary>
    public static int GetDefaultOrder(LayerType type) => type switch
    {
        LayerType.BoardOutline => 0,
        LayerType.BottomCopper => 1,
        LayerType.BottomSoldermask => 2,
        LayerType.BottomSilkscreen => 3,
        LayerType.InnerCopper => 4,
        LayerType.TopCopper => 5,
        LayerType.TopSoldermask => 6,
        LayerType.TopSilkscreen => 7,
        LayerType.Drill => 8,
        _ => 9,
    };
}
