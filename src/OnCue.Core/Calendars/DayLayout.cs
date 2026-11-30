namespace OnCue.Core.Calendars;

public readonly record struct LayoutSlot<T>(T Item, int Column, int Columns);

/// <summary>
/// Lays out timed events for a day view: overlapping events sit side by side. Events are grouped into
/// clusters of transitively-overlapping items; each cluster gets as many columns as it needs, and every
/// item takes the first free column.
/// </summary>
public static class DayLayout
{
    public static IReadOnlyList<LayoutSlot<T>> Compute<T>(IEnumerable<T> items, Func<T, DateTimeOffset> start, Func<T, DateTimeOffset> end)
    {
        var sorted = items
            .Select(i => (Item: i, Start: start(i), End: Max(end(i), start(i).AddMinutes(15)))) // tiny events still take space
            .OrderBy(x => x.Start)
            .ThenByDescending(x => x.End)
            .ToList();

        var result = new List<LayoutSlot<T>>(sorted.Count);
        var cluster = new List<(T Item, int Column)>();
        var columnEnds = new List<DateTimeOffset>();
        var clusterEnd = DateTimeOffset.MinValue;

        void Flush()
        {
            var columns = Math.Max(columnEnds.Count, 1);
            result.AddRange(cluster.Select(c => new LayoutSlot<T>(c.Item, c.Column, columns)));
            cluster.Clear();
            columnEnds.Clear();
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

            cluster.Add((item, column));
            clusterEnd = cluster.Count == 1 ? e : Max(clusterEnd, e);
        }

        Flush();
        return result;
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
