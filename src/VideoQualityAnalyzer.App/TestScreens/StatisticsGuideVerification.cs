using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace VideoQualityAnalyzer.App;

public partial class StatisticsGraph
{
    internal void VerifyGuideDrag()
    {
        void Drag(ComboBox box, double value)
        {
            var guide = guides.Single(g => g.Box == box);
            var point = new Point(guide.Bounds.Left + 2, guide.Line.Y1);
            if (HitGuide(point) != guide) throw new InvalidDataException("ラベルの判定に失敗しました。");
            var before = box.Text;
            BeginGuide(guide, point.Y);
            var y = plotArea.Top + plotArea.Height * (maximum - value) / (maximum - minimum);
            PreviewGuide(y);
            if (box.Text != before || Math.Abs(guide.Line.Y1 - y) > 0.01 ||
                (guide.Band != null && Canvas.GetTop(guide.Band) != guide.Line.Y1))
                throw new InvalidDataException("ドラッグ中の線または色帯が不正です。");
            CommitGuide();
        }
        var line = guides.Single(g => g.Box == First).Line;
        if (HitGuide(new Point(plotArea.Left + 150, line.Y1 + 3))?.Box != First)
            throw new InvalidDataException("下位ラインの判定に失敗しました。");
        Drag(Threshold, 80.25);
        Drag(First, selected!.Percentile(25)!.Value);
        Drag(Second, selected.Percentile(25)!.Value);
        if (limit != 80.25 || FirstPercent != 25 || SecondPercent != 25)
            throw new InvalidDataException("ドラッグ後の入力値が不正です。");
        Drag(Second, selected.Percentile(5)!.Value);
        Drag(First, selected.Percentile(1)!.Value);
        Drag(Threshold, 85);
    }
}
