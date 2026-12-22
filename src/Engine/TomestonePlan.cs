using System.Collections.Generic;
using System.Linq;

namespace AutoPalace.Engine;

/// <summary>Which tomestones are at their "spend at" line. Pure, for the tests.</summary>
public static class TomestonePlan
{
    /// <summary>
    /// The names of the tomestones at or over their line. A line of 0 means that tomestone is never a reason
    /// to shop.
    /// </summary>
    public static List<string> OverTheLine(IEnumerable<(string Name, int Have, int SpendAt)> tomestones)
        => tomestones.Where(t => t.SpendAt > 0 && t.Have >= t.SpendAt).Select(t => t.Name).ToList();
}
