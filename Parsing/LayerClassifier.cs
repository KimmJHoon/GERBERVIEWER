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
        (@"\.(drl|pun)$", LayerType.Drill,          "Drill"),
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

        var described = ClassifyDescriptiveName(lower);
        if (described != null) return described;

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
        if (lower.EndsWith(".pho") || lower.EndsWith(".gbr") || lower.EndsWith(".ger") || lower.EndsWith(".gdo"))
            return new ClassifyResult(LayerType.Other, Path.GetFileNameWithoutExtension(fileName));

        return null;
    }

    /// <summary>
    /// Aperture list that goes with RS-274-D Gerber files, which do not carry
    /// their own aperture definitions (VeriBest "format00.map").
    /// </summary>
    public static bool IsApertureTable(string fileName) =>
        fileName.EndsWith(".map", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Names that describe the layer in words, such as "5_phy1-top.pho",
    /// "6_phy2-gnd.pho", "3_t-silk.pho", "9_b-mask.pho" or "11_drill.pho".
    /// </summary>
    private static ClassifyResult? ClassifyDescriptiveName(string lower)
    {
        if (lower.EndsWith(".drl") || lower.EndsWith(".pun")) return null; // handled by the drill rule

        var phy = Regex.Match(lower, @"phy(\d+)");
        if (phy.Success)
        {
            var number = int.Parse(phy.Groups[1].Value);
            if (lower.Contains("top")) return new ClassifyResult(LayerType.TopCopper, "Copper");
            if (lower.Contains("bot")) return new ClassifyResult(LayerType.BottomCopper, "Copper");
            return new ClassifyResult(LayerType.InnerCopper, $"Copper (L{number})");
        }

        // "Toplayer", "Botsilk", "Topsold", "botmask", "topside", "bottom_layer"
        const string top = @"(?<![a-z])top[-_ ]?";
        const string bot = @"(?<![a-z])bot(tom)?[-_ ]?";
        if (Regex.IsMatch(lower, top + "silk")) return new ClassifyResult(LayerType.TopSilkscreen, "Silkscreen");
        if (Regex.IsMatch(lower, bot + "silk")) return new ClassifyResult(LayerType.BottomSilkscreen, "Silkscreen");
        if (Regex.IsMatch(lower, top + "(sold|mask)")) return new ClassifyResult(LayerType.TopSoldermask, "Soldermask");
        if (Regex.IsMatch(lower, bot + "(sold|mask)")) return new ClassifyResult(LayerType.BottomSoldermask, "Soldermask");
        if (Regex.IsMatch(lower, top + "(layer|side|copper)")) return new ClassifyResult(LayerType.TopCopper, "Copper");
        if (Regex.IsMatch(lower, bot + "(layer|side|copper)")) return new ClassifyResult(LayerType.BottomCopper, "Copper");

        // "gnd-2nd", "vcc-3th": an inner layer named by its position
        var ordinal = Regex.Match(lower, @"(?<![a-z0-9])(\d{1,2})(st|nd|rd|th)(?![a-z])");
        if (ordinal.Success && lower.EndsWith(".gdo"))
            return new ClassifyResult(LayerType.InnerCopper, $"Copper (L{int.Parse(ordinal.Groups[1].Value)})");

        // "t-silk", "t_silk", "tsilk" - the letter must not be part of a longer word
        if (Regex.IsMatch(lower, @"(?<![a-z])t[-_ ]?silk")) return new ClassifyResult(LayerType.TopSilkscreen, "Silkscreen");
        if (Regex.IsMatch(lower, @"(?<![a-z])b[-_ ]?silk")) return new ClassifyResult(LayerType.BottomSilkscreen, "Silkscreen");
        if (Regex.IsMatch(lower, @"(?<![a-z])t[-_ ]?mask")) return new ClassifyResult(LayerType.TopSoldermask, "Soldermask");
        if (Regex.IsMatch(lower, @"(?<![a-z])b[-_ ]?mask")) return new ClassifyResult(LayerType.BottomSoldermask, "Soldermask");

        // Drill drawing plotted as Gerber: carries the board outline, like PADS "dd"
        if (Regex.IsMatch(lower, @"(?<![a-z])drill\.(pho|gbr|ger)$"))
            return new ClassifyResult(LayerType.BoardOutline, "Outline");

        return null;
    }

    /// <summary>
    /// Classify a set of files opened together. Knowing the whole set settles
    /// what a single name cannot: with "phy1-top" and "phy2-gnd" the second is
    /// the bottom layer of a 2-layer board, but an inner layer of a 4-layer one.
    /// </summary>
    public static Dictionary<string, ClassifyResult?> ClassifyAll(IEnumerable<string> fileNames)
    {
        var names = fileNames.ToList();
        var results = new Dictionary<string, ClassifyResult?>();
        foreach (var name in names)
            results[name] = Classify(name);

        var numbered = names
            .Select(n => (Name: n, Match: Regex.Match(n.ToLowerInvariant(), @"phy(\d+)")))
            .Where(x => x.Match.Success && results[x.Name] != null)
            .Select(x => (x.Name, Number: int.Parse(x.Match.Groups[1].Value)))
            .OrderBy(x => x.Number)
            .ToList();

        if (numbered.Count >= 2)
        {
            bool hasTop = results.Values.Any(r => r?.Type == LayerType.TopCopper);
            bool hasBottom = results.Values.Any(r => r?.Type == LayerType.BottomCopper);

            var first = numbered[0];
            var last = numbered[^1];
            if (!hasTop && results[first.Name]!.Type == LayerType.InnerCopper)
                results[first.Name] = new ClassifyResult(LayerType.TopCopper, "Copper");
            if (!hasBottom && results[last.Name]!.Type == LayerType.InnerCopper)
                results[last.Name] = new ClassifyResult(LayerType.BottomCopper, "Copper");
        }

        // PADS names: artNNN / smNNN carry the layer number. The highest copper
        // number in the set is the bottom layer (art004 on 4 layers, art006 on 6).
        var art = names
            .Select(n => (Name: n, Match: Regex.Match(n.ToLowerInvariant(), @"^art(\d{3})")))
            .Where(x => x.Match.Success)
            .Select(x => (x.Name, Number: int.Parse(x.Match.Groups[1].Value)))
            .ToList();

        // Only when the set runs from art001: with "Toplayer/Botlayer" named
        // separately, art002 and art003 are both inner layers.
        bool namedOuter = results.Any(r => r.Value != null && !r.Key.StartsWith("art", StringComparison.OrdinalIgnoreCase) &&
            r.Value.Type is LayerType.TopCopper or LayerType.BottomCopper);
        if (art.Count >= 2 && art.Any(x => x.Number == 1) && !namedOuter)
        {
            int bottom = art.Max(x => x.Number);
            foreach (var (name, number) in art)
            {
                results[name] = number == 1 ? new ClassifyResult(LayerType.TopCopper, "Copper")
                    : number == bottom ? new ClassifyResult(LayerType.BottomCopper, "Copper")
                    : new ClassifyResult(LayerType.InnerCopper, $"Copper (L{number})");
            }

            foreach (var name in names)
            {
                var sm = Regex.Match(name.ToLowerInvariant(), @"^sm(\d{3})");
                if (!sm.Success) continue;
                int number = int.Parse(sm.Groups[1].Value);
                if (number == 1) results[name] = new ClassifyResult(LayerType.TopSoldermask, "Soldermask");
                else if (number == bottom) results[name] = new ClassifyResult(LayerType.BottomSoldermask, "Soldermask");
            }
        }

        return results;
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
