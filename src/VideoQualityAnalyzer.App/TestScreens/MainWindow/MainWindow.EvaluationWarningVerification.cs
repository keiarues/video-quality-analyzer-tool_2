using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private Task VerifyMainEvaluationWarningAsync()
    {
        try
        {
            var reference = videos.Single(entry => entry.IsReference).Descriptor;
            var candidate = videos.Single(entry => !entry.IsReference);
            if (EvaluationStartWarning.Message(reference, [candidate.Descriptor]) is null)
                throw new InvalidDataException("条件が異なる2本を指定してください。");
            var warningCount = 0;
            var settingsShown = false;
            evaluationWarningForVerification = (message, title, buttons, icon) =>
            {
                if (Application.Current.Windows.OfType<EvaluationSettingsWindow>().Any() ||
                    title != "品質評価の条件" || buttons != MessageBoxButton.OK ||
                    icon != MessageBoxImage.Warning || !message.Contains("画素の縦横比") ||
                    (Math.Abs(reference.AverageFrameRate - candidate.Descriptor.AverageFrameRate) > 0.001 &&
                     !message.Contains("低い方のfps")))
                    throw new InvalidDataException("警告の内容・ボタン・表示順が不正です。");
                warningCount++;
                return MessageBoxResult.OK;
            };
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                var settings = Application.Current.Windows.OfType<EvaluationSettingsWindow>().Single();
                settingsShown = true;
                settings.Close();
            }));
            EvaluationRangeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (warningCount != 1 || !settingsShown || evaluationCancellation is not null)
                throw new InvalidDataException("警告後に評価設定画面が開きません。");
            Console.WriteLine("品質評価の条件警告：OKのみ・警告アイコン・設定画面の表示順が合格");
            Application.Current.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
        finally { evaluationWarningForVerification = null; }
        return Task.CompletedTask;
    }
}
