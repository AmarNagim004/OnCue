namespace OnCue.Core.Calendars;

/// <summary>Where an event goes: one of <paramref name="Columns"/> equal columns or, when cascaded, a layer (<paramref name="Column"/> = depth).</summary>
/// <param name="Cascaded">It lies on (or under) the events it overlaps, each layer a step further in, instead of beside them.</param>
/// <param name="IsUnder">Another event lies on it.</param>
public readonly record struct LayoutSlot<T>(T Item, int Column, int Columns, bool Cascaded = false, bool IsUnder = false)
{
    /// <summary>A cascaded layer starts this far in (a quarter of the day), less when there are many.</summary>
    private double Indent => Columns < 2 ? 0 : Math.Min(0.25, 0.5 / (Columns - 1));

    /// <summary>Left edge, as a fraction of the day's width.</summary>
    public double Left => Cascaded ? Column * Indent : (double)Column / Columns;

    /// <summary>Width, as a fraction of the day's width.</summary>
    public double Width => Cascaded ? 1 - Left : 1.0 / Columns;

    /// <summary>Drawn over another event (needs an edge to stand out).</summary>
    public bool IsOnTop => Cascaded && Column > 0;
}

/// <summary>
/// Lays out timed events for a day view. Events are grouped into clusters of transitively-overlapping items.
/// When everything that overlaps starts well apart (<see cref="CascadeGap"/>), a later event lies on top of the
/// earlier one, a step in from the left, and gets the rest of the width: the earlier one's title stays readable above
/// it. Otherwise they sit side by side: the cluster gets as many columns as it needs, and every item takes the first
/// free column.
/// </summary>
public static class DayLayout
{
    /// <summary>Overlapping events that start at least this far apart are cascaded.</summary>
    public static readonly TimeSpan CascadeGap = TimeSpan.FromMinutes(60);

    public static IReadOnlyList<LayoutSlot<T>> Compute<T>(IEnumerable<T> items, Func<T, DateTimeOffset> start, Func<T, DateTimeOffset> end)
    {
        var sorted = items
            .Select(i => (Item: i, Start: start(i), End: Max(end(i), start(i).AddMinutes(15)))) // tiny events still take space
            .OrderBy(x => x.Start)
            .ThenByDescending(x => x.End)
            .ToList();

        var result = new List<LayoutSlot<T>>(sorted.Count);
        var cluster = new List<(T Item, DateTimeOffset Start, DateTimeOffset End, int Column)>();
        var columnEnds = new List<DateTimeOffset>();
        var clusterEnd = DateTimeOffset.MinValue;

        void Flush()
        {
            if (Cascade() is { } depths)
            {
                var layers = depths.Max() + 1;
                result.AddRange(cluster.Select((c, i) => new LayoutSlot<T>(c.Item, depths[i], layers, Cascaded: true,
                    IsUnder: cluster.Skip(i + 1).Any(later => later.Start < c.End))));
            }
            else
            {
                var columns = Math.Max(columnEnds.Count, 1);
                result.AddRange(cluster.Select(c => new LayoutSlot<T>(c.Item, c.Column, columns)));
            }

            cluster.Clear();
            columnEnds.Clear();
        }

        // The layer of each event in the cluster (one above the highest it overlaps), or null when two overlapping
        // events start too close together to lie on top of each other.
        int[]? Cascade()
        {
            if (cluster.Count < 2)
            {
                return null;
            }

            var depths = new int[cluster.Count];
            for (var i = 1; i < cluster.Count; i++)
            {
                for (var j = 0; j < i; j++)
                {
                    if (cluster[j].End <= cluster[i].Start)
                    {
                        continue;
                    }

                    if (cluster[i].Start - cluster[j].Start < CascadeGap)
                    {
                        return null;
                    }

                    depths[i] = Math.Max(depths[i], depths[j] + 1);
                }
            }

            return depths;
        }

        foreach (var (item, s, e) in sorted)
        {
            if (cluster.Count > 0 && s >= clusterEnd)
            {
                Flush();
            }

            var column = columnEnds.FindIndex(end => end <= s);
            if (column < 0)
            {
                column = columnEnds.Count;
                columnEnds.Add(e);
            }
            else
            {
                columnEnds[column] = e;
            }

            cluster.Add((item, s, e, column));
            clusterEnd = cluster.Count == 1 ? e : Max(clusterEnd, e);
        }

        Flush();
        return result;
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
