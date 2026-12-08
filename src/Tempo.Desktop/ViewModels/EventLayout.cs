namespace Tempo.Desktop.ViewModels;

public static class EventLayout
{
    /// <summary>
    /// Side-by-side column assignment. Events that transitively overlap share a cluster and its column count;
    /// an event after a cluster ends gets full width again.
    /// </summary>
    public static (int Column, int Columns)[] Arrange(IReadOnlyList<(int Start, int End)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var result = new (int Column, int Columns)[items.Count];
        var order = Enumerable.Range(0, items.Count)
            .OrderBy(i => items[i].Start).ThenByDescending(i => items[i].End).ToList();

        var columnEnds = new List<int>();
        var cluster = new List<int>();
        var clusterEnd = int.MinValue;

        void Flush()
        {
            foreach (var i in cluster) result[i] = (result[i].Column, columnEnds.Count);
            cluster.Clear();
            columnEnds.Clear();
        }

        foreach (var i in order)
        {
            if (cluster.Count > 0 && items[i].Start >= clusterEnd) Flush();
            var col = columnEnds.FindIndex(e => e <= items[i].Start);
            if (col < 0) { columnEnds.Add(0); col = columnEnds.Count - 1; }
            columnEnds[col] = items[i].End;
            result[i] = (col, 0);
            cluster.Add(i);
            clusterEnd = cluster.Count == 1 ? items[i].End : Math.Max(clusterEnd, items[i].End);
        }
        Flush();
        return result;
    }
}
