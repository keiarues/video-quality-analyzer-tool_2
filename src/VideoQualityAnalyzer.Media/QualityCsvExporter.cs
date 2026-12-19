using System.Globalization;
using System.Text;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

public sealed record QualityCsvItem(VideoDescriptor Video, string Group);

public static class QualityCsvExporter
{
    public static string Statistics(VideoDescriptor reference, IEnumerable<QualityStatistics> rows, double threshold,
        int firstPercent = 1, int secondPercent = 5)
    {
        var builder = new StringBuilder($"元動画名,比較動画名,グループ,ビットレートkbps,指標,評価条件,評価fps,評価数,有限値数,平均値,中央値,下位{firstPercent}%点,下位{secondPercent}%点,最低値,最高値,母標準偏差,最低フレーム番号,最低時刻秒,しきい値,未満フレーム数,未満割合%,未満秒数,評価格子\r\n");
        foreach (var row in rows)
        {
            var count = row.Below(threshold);
            AppendRow(builder, [Escape(reference.Name), Escape(row.Name), Escape(row.Group), Number(row.Video.AverageBitrateKbps),
                QualityMetricName.Display(row.Result.Metric), Escape(row.Result.Selection.Description), Number(row.Rate),
                Integer(row.Count), Integer(row.FiniteCount), Number(row.Overall), Number(row.Median), Number(row.Percentile(firstPercent)),
                Number(row.Percentile(secondPercent)), Number(row.Minimum), Number(row.Maximum), Number(row.Deviation),
                row.MinimumFrame is long frame ? Integer(frame) : "", Number(row.MinimumSeconds), Number(threshold),
                Integer(count), Number(row.Count > 0 ? 100d * count / row.Count : null),
                Number(row.Rate > 0 ? count / row.Rate : null), Escape(row.Result.EvaluationRasterDescription ?? "")]);
        }
        return builder.ToString();
    }

    public static string Summary(VideoDescriptor reference, IEnumerable<QualityCsvItem> videos,
        IDictionary<(string VideoId, QualityMetric Metric), QualityResult> results)
    {
        var partial = results.Values.Any(result => result.Selection.IsPartial);
        var builder = new StringBuilder("比較動画番号,元動画名,比較動画名,グループ,幅,高さ,fps,長さ秒,ビットレートkbps,ビットレート取得元");
        foreach (var metric in Enum.GetValues<QualityMetric>()) builder.Append(',').Append(QualityMetricName.Display(metric));
        if (partial)
        {
            foreach (var metric in Enum.GetValues<QualityMetric>())
                builder.Append(',').Append(QualityMetricName.Display(metric)).Append("評価条件,").Append(QualityMetricName.Display(metric)).Append("集計フレーム数");
            foreach (var metric in Enum.GetValues<QualityMetric>()) builder.Append(',').Append(QualityMetricName.Display(metric)).Append("評価方式");
        }
        foreach (var metric in Enum.GetValues<QualityMetric>())
            builder.Append(',').Append(QualityMetricName.Display(metric)).Append("評価格子");
        builder.Append("\r\n");
        var number = 0;
        foreach (var item in videos.Where(item => HasResult(item.Video, results)))
        {
            var video = item.Video;
            number++;
            var values = new List<string>
            {
                Integer(number), Escape(reference.Name), Escape(video.Name), Escape(item.Group),
                Integer(video.Width), Integer(video.Height), Number(video.AverageFrameRate),
                Number(video.Duration.TotalSeconds), Number(video.AverageBitrateKbps),
                Escape(SourceName(video.BitrateSource))
            };
            foreach (var metric in Enum.GetValues<QualityMetric>())
                values.Add(results.TryGetValue((video.Id, metric), out var result) ? Number(result.Average) : "");
            if (partial)
                foreach (var metric in Enum.GetValues<QualityMetric>())
                {
                    var found = results.TryGetValue((video.Id, metric), out var result);
                    values.Add(found ? Escape(result!.Selection.Description + "（評価対象のみの集計）") : "");
                    values.Add(found ? Integer(result!.EvaluatedFrameCount > 0 ? result.EvaluatedFrameCount : result.Frames.Count) : "");
                }
            if (partial)
                foreach (var metric in Enum.GetValues<QualityMetric>())
                    values.Add(results.TryGetValue((video.Id, metric), out var result) ? Escape(result.MethodDescription) : "");
            foreach (var metric in Enum.GetValues<QualityMetric>())
                values.Add(results.TryGetValue((video.Id, metric), out var result)
                    ? Escape(result.EvaluationRasterDescription ?? "条件未記録") : "");
            AppendRow(builder, values);
        }
        return builder.ToString();
    }

    public static string Frames(VideoDescriptor reference, IEnumerable<QualityCsvItem> videos,
        IDictionary<(string VideoId, QualityMetric Metric), QualityResult> results)
    {
        var partial = results.Values.Any(result => result.Selection.IsPartial);
        var builder = new StringBuilder("比較動画番号,元動画名,比較動画名,グループ,指標,フレーム番号,時刻秒,評価値" +
            (partial ? ",評価条件,評価方式" : "") + ",評価格子\r\n");
        var number = 0;
        foreach (var item in videos.Where(item => HasResult(item.Video, results)))
        {
            var video = item.Video;
            number++;
            foreach (var metric in Enum.GetValues<QualityMetric>())
            {
                if (!results.TryGetValue((video.Id, metric), out var result)) continue;
                foreach (var frame in result.Frames.OrderBy(frame => frame.Number))
                {
                    var values = new List<string> { Integer(number), Escape(reference.Name), Escape(video.Name),
                        Escape(item.Group), QualityMetricName.Display(metric), Integer(frame.Number),
                        result.FrameRateFor(video) > 0 ? Number(frame.Number / result.FrameRateFor(video)) : "",
                        Number(frame.Value) };
                    if (partial) { values.Add(Escape(result.Selection.Description)); values.Add(Escape(result.MethodDescription)); }
                    values.Add(Escape(result.EvaluationRasterDescription ?? "条件未記録"));
                    AppendRow(builder, values);
                }
            }
        }
        return builder.ToString();
    }

    public static bool HasResults(IEnumerable<QualityCsvItem> videos,
        IDictionary<(string VideoId, QualityMetric Metric), QualityResult> results) =>
        videos.Any(item => HasResult(item.Video, results));

    public static Task SaveAsync(string path, bool frames, VideoDescriptor reference,
        IEnumerable<QualityCsvItem> videos,
        IDictionary<(string VideoId, QualityMetric Metric), QualityResult> results) =>
        SaveAsync(path, frames ? Frames(reference, videos, results) : Summary(reference, videos, results));

    public static async Task SaveAsync(string path, string content)
    {
        var fullPath = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(fullPath)!, "." + Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, content, new UTF8Encoding(true));
            File.Move(temporary, fullPath, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static bool HasResult(VideoDescriptor video,
        IDictionary<(string VideoId, QualityMetric Metric), QualityResult> results) =>
        Enum.GetValues<QualityMetric>().Any(metric => results.ContainsKey((video.Id, metric)));

    private static string SourceName(BitrateSource source) => source switch
    {
        BitrateSource.VideoStream => "映像ストリーム",
        BitrateSource.Container => "コンテナー",
        BitrateSource.FileSizeEstimate => "ファイルサイズ換算",
        _ => ""
    };

    private static string Number(double? value) => value == double.PositiveInfinity ? "inf" :
        value is { } number && double.IsFinite(number) ? number.ToString("G17", CultureInfo.InvariantCulture) : "";
    private static string Integer(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Escape(string value)
    {
        // ファイル名やグループ名が表計算ソフトの数式として実行されないようにする。
        var text = value.TrimStart();
        if (text.Length > 0 && "=+-@".Contains(text[0])) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static void AppendRow(StringBuilder builder, IEnumerable<string> values) =>
        builder.Append(string.Join(',', values)).Append("\r\n");
}
