using System.Windows;

namespace VideoQualityAnalyzer.App;

internal sealed record FileGraphLabel(Point Anchor, Size Size);

internal sealed record FileGraphLabelLayoutResult(IReadOnlyList<Rect> GroupNames, IReadOnlyList<Rect> Values);

// 画面とPNGの座標系で同じ候補順・衝突判定を使う。文字の実寸は呼び出し側で測る。
internal static class FileGraphLabelLayout
{
    private const double Gap = 8;

    public static FileGraphLabelLayoutResult Arrange(Rect plot, IReadOnlyList<Point> points,
        IReadOnlyList<FileGraphLabel> groupNames, IReadOnlyList<FileGraphLabel> values,
        IReadOnlyList<double>? pointRadii = null, IReadOnlyList<bool>? priorityValues = null)
    {
        if (pointRadii is not null && pointRadii.Count != points.Count)
            throw new ArgumentException("点と半径の件数が異なります。", nameof(pointRadii));
        if (priorityValues is not null && priorityValues.Count != values.Count)
            throw new ArgumentException("評価値と優先度の件数が異なります。", nameof(priorityValues));
        var pointBounds = points.Select((point, index) =>
        {
            var radius = (pointRadii?[index] ?? FileGraphPointStyle.NormalDiameter / 2) + 2;
            return new Rect(point.X - radius, point.Y - radius, radius * 2, radius * 2);
        }).ToArray();
        double RadiusAt(Point anchor)
        {
            if (pointRadii is null) return FileGraphPointStyle.NormalDiameter / 2;
            var radius = points.Select((point, index) => point == anchor ? pointRadii[index] : 0)
                .DefaultIfEmpty(0).Max();
            return radius > 0 ? radius : FileGraphPointStyle.NormalDiameter / 2;
        }
        var names = new List<Rect>(groupNames.Count);
        foreach (var label in groupNames)
            names.Add(Choose(label, plot, pointBounds, names, [], RadiusAt(label.Anchor)));
        var valueBounds = Enumerable.Repeat(Rect.Empty, values.Count).ToArray();
        foreach (var index in Enumerable.Range(0, values.Count)
            .OrderByDescending(index => priorityValues?[index] ?? false))
        {
            var label = values[index];
            var candidate = Choose(label, plot, pointBounds, names, valueBounds, RadiusAt(label.Anchor));
            // 密集時は点のツールチップと凡例に値を残し、グラフ内の数値だけを省略する。
            valueBounds[index] = Overlaps(candidate, pointBounds) || Overlaps(candidate, names) ||
                Overlaps(candidate, valueBounds) ? Rect.Empty : candidate;
        }
        return new FileGraphLabelLayoutResult(names, valueBounds);
    }

    private static Rect Choose(FileGraphLabel label, Rect plot, IReadOnlyList<Rect> points,
        IReadOnlyList<Rect> names, IReadOnlyList<Rect> values, double pointRadius)
    {
        var width = label.Size.Width;
        var height = label.Size.Height;
        var x = label.Anchor.X;
        var y = label.Anchor.Y;
        var offset = pointRadius + Gap;
        Rect[] candidates =
        [
            new(x + offset, y - height / 2, width, height),
            new(x - offset - width, y - height / 2, width, height),
            new(x - width / 2, y - offset - height, width, height),
            new(x - width / 2, y + offset, width, height),
            new(x + offset, y - offset - height, width, height),
            new(x - offset - width, y - offset - height, width, height),
            new(x + offset, y + offset, width, height),
            new(x - offset - width, y + offset, width, height)
        ];
        Rect Fit(Rect candidate) => new(Math.Clamp(candidate.X, plot.Left, Math.Max(plot.Left, plot.Right - width)),
            Math.Clamp(candidate.Y, plot.Top, Math.Max(plot.Top, plot.Bottom - height)), width, height);
        double Score(Rect candidate)
        {
            double score = 0;
            foreach (var point in points) if (candidate.IntersectsWith(point)) score += 1_000_000 + Area(Rect.Intersect(candidate, point)) * 1000;
            foreach (var name in names) if (candidate.IntersectsWith(name)) score += 1_000_000 + Area(Rect.Intersect(candidate, name)) * 1000;
            foreach (var value in values) if (!value.IsEmpty && candidate.IntersectsWith(value)) score += 10_000 + Area(Rect.Intersect(candidate, value)) * 10;
            return score;
        }
        return candidates.Select(Fit).OrderBy(Score).First();
    }

    private static double Area(Rect rectangle) => rectangle.Width * rectangle.Height;

    private static bool Overlaps(Rect candidate, IReadOnlyList<Rect> obstacles) =>
        obstacles.Any(obstacle => !obstacle.IsEmpty && candidate.IntersectsWith(obstacle));
}
