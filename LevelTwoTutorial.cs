using System;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace EyeGazeApiViability
{
    public sealed partial class LevelOnePreview
    {
        private readonly LevelTwoDiagnostics levelTwoStats = new LevelTwoDiagnostics();
        private Grid levelTwoPanel;
        private Canvas levelTwoField, shuffleTable;
        private Button levelTwoBack;
        private Button[] levelTwoBackButtons;
        private TextBlock levelTwoWords, levelTwoStatus, levelTwoPower;
        private Ellipse levelTwoTarget, shufflePuck;
        private DispatcherTimer levelTwoTimer;
        private int dwellStage, dwellTrial, dwellRepeats, shuffleScore, shuffleMarker;
        private bool dwellReady, dwellNeedsAway, dwellRetry, mouseInside;
        private DateTimeOffset dwellStart, dwellFirst, dwellLast, dwellOutside, puckStart;
        private double releasePower, puckEnd;
        private Point dwellCenter;
        private bool dwellMeasured { get { return live && !mouseOnlyFallback; } }
        private static SolidColorBrush DwellBrush(Color c) { return new SolidColorBrush(c); }
        private TextBlock DwellText(double size, Color c)
        {
            return new TextBlock { FontFamily = new FontFamily("Comic Sans MS"), FontWeight = Windows.UI.Text.FontWeights.Bold,
                Foreground = DwellBrush(c), FontSize = size, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        }
        private void BuildLevelTwo()
        {
            if (levelTwoPanel != null) return;
            levelTwoPanel = new Grid { Background = DwellBrush(Colors.Black), Visibility = Visibility.Collapsed };
            levelTwoField = new Canvas { Background = DwellBrush(Colors.Black) };
            levelTwoPanel.Children.Add(levelTwoField);
            levelTwoField.SizeChanged += (a,b) => LayoutLevelTwo();
            levelTwoWords = DwellText(42, Color.FromArgb(255,105,230,255));
            levelTwoWords.VerticalAlignment = VerticalAlignment.Center;
            levelTwoWords.Margin = new Thickness(80);
            levelTwoPanel.Children.Add(levelTwoWords);
            levelTwoStatus = DwellText(23, Colors.Gold);
            levelTwoStatus.VerticalAlignment = VerticalAlignment.Top;
            levelTwoStatus.Margin = new Thickness(180,20,20,0);
            levelTwoPanel.Children.Add(levelTwoStatus);
            levelTwoTarget = new Ellipse { Width = 112, Height = 112, Fill = DwellBrush(Color.FromArgb(255,38,91,150)),
                Stroke = DwellBrush(Colors.Gold), StrokeThickness = 3, Visibility = Visibility.Collapsed };
            levelTwoField.Children.Add(levelTwoTarget);
            levelTwoPower = DwellText(15, Colors.White);
            levelTwoField.Children.Add(levelTwoPower);
            shuffleTable = new Canvas { Width = 300, Height = 290, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            levelTwoField.Children.Insert(0, shuffleTable);
            var board = new Rectangle { Width = 300, Height = 290, Fill = DwellBrush(Color.FromArgb(255,207,171,112)),
                Stroke = DwellBrush(Color.FromArgb(255,99,62,33)), StrokeThickness = 8 };
            shuffleTable.Children.Add(board);
            for (int i = 0; i < 3; i++)
            {
                var line = new Line { X1 = 9, X2 = 291, Y1 = 40 + i*30, Y2 = 40 + i*30, Stroke = DwellBrush(Colors.SaddleBrown), StrokeThickness = 2 };
                shuffleTable.Children.Add(line);
                var label = DwellText(17, Colors.Black); label.Text = (3-i).ToString();
                Canvas.SetLeft(label, 22); Canvas.SetTop(label, 16+i*30); shuffleTable.Children.Add(label);
            }
            shufflePuck = new Ellipse { Width = 28, Height = 28, Fill = DwellBrush(Colors.DodgerBlue), Stroke = DwellBrush(Colors.White), StrokeThickness = 2 };
            Canvas.SetLeft(shufflePuck, 136); shuffleTable.Children.Add(shufflePuck);
            levelTwoBack = new Button { Content = "BACK", Style = (Style)Resources["DangerGazeButton"], MinWidth = 155, MinHeight = 86,
                FontSize = 22, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20,16,0,0) };
            levelTwoBack.Click += OnBackToLevels;
            levelTwoPanel.Children.Add(levelTwoBack);
            levelTwoBackButtons = new[] { levelTwoBack };
            RootLayout.Children.Insert(RootLayout.Children.IndexOf(CursorOverlay), levelTwoPanel);
            levelTwoTarget.PointerEntered += (a,b) => { if (!live) mouseInside = true; };
            levelTwoTarget.PointerExited += (a,b) => { if (!live) mouseInside = false; };
            levelTwoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            levelTwoTimer.Tick += LevelTwoTick;
        }
        private void StartLevelTwo()
        {
            BuildLevelTwo();
            ShowScreen(AppScreen.LevelTwo);
            levelTwoStats.Begin();
            dwellStage = 0; dwellTrial = 0; dwellRepeats = 0; shuffleScore = 0; shuffleMarker = -1;
            levelTwoTimer.Start();
            BeginDwellStage();
        }
        private void StopLevelTwo()
        {
            if (levelTwoTimer != null) levelTwoTimer.Stop();
            dwellReady = false; mouseInside = false; puckStart = default(DateTimeOffset);
            ResetLevelTwoHold();
            if (targetDwellWheel != null) targetDwellWheel.SetReleaseMarker(null);
            if (currentScreen == AppScreen.LevelTwo) StopLessonNarration();
        }
        private void ResetLevelTwoHold()
        {
            dwellStart = dwellOutside = dwellLast = default(DateTimeOffset);
            if (targetDwellWheel != null) targetDwellWheel.Hide();
        }
        private void BeginDwellStage()
        {
            dwellReady = false; dwellTrial = 0; dwellRepeats = 0;
            dwellFirst = default(DateTimeOffset); dwellRetry = false;
            ResetLevelTwoHold(); targetDwellWheel.SetReleaseMarker(null);
            levelTwoTarget.Visibility = Visibility.Collapsed;
            levelTwoPower.Text = "";
            shuffleTable.Visibility = Visibility.Collapsed;
            string[] prompts = {
                "Look at each circle and hold your gaze until the selection timer completes.",
                "Look at the circle until the timer starts. Then look away before it completes.",
                "Select the circle, look away, then return to select it again. Select each circle three times.",
                "Great job! On to shuffleboard. Look at Shoot to build power. The ring fills and empties. Look away when the ring reaches the yellow marker to release the puck."
            };
            levelTwoWords.Text = prompts[dwellStage];
            levelTwoWords.Visibility = Visibility.Visible;
            levelTwoStatus.Text = dwellStage == 3 ? "SHUFFLEBOARD" : "DWELL CONTROL";
            _ = NarrateLessonAsync(prompts[dwellStage], AppScreen.LevelTwo, () =>
            {
                levelTwoWords.Visibility = Visibility.Collapsed;
                if (dwellStage == 3) shuffleTable.Visibility = Visibility.Visible;
                PresentDwellTarget();
            }, 3000);
        }
        private void LayoutLevelTwo()
        {
            if (levelTwoField == null) return;
            double w = levelTwoField.ActualWidth, h = levelTwoField.ActualHeight;
            if (w < 240 || h < 240) return;
            if (dwellStage == 3)
            {
                double scale = Math.Min(1, Math.Max(.35,(h-215)/290));
                shuffleTable.RenderTransform = new ScaleTransform { ScaleX = scale, ScaleY = scale };
                Canvas.SetLeft(shuffleTable, (w-300*scale)/2); Canvas.SetTop(shuffleTable, 75);
                dwellCenter = new Point(w/2, h-75);
            }
            else dwellCenter = new Point(Clamp(dwellCenter.X, 90, w-90), Clamp(dwellCenter.Y, 145, h-85));
            double size = dwellStage == 3 ? 64 : 112;
            levelTwoTarget.Width = levelTwoTarget.Height = size;
            Canvas.SetLeft(levelTwoTarget, dwellCenter.X-size/2); Canvas.SetTop(levelTwoTarget, dwellCenter.Y-size/2);
            levelTwoPower.Width = size; Canvas.SetLeft(levelTwoPower, dwellCenter.X-size/2);
            Canvas.SetTop(levelTwoPower, dwellCenter.Y-10);
            gazeButtonBounds.Clear();
        }
        private void PresentDwellTarget()
        {
            ResetLevelTwoHold(); dwellFirst = default(DateTimeOffset); dwellRetry = false;
            dwellNeedsAway = true; dwellReady = true; mouseInside = false;
            double w = levelTwoField.ActualWidth, h = levelTwoField.ActualHeight;
            if (dwellStage != 3)
                dwellCenter = new Point(100 + placementRandom.NextDouble()*Math.Max(1,w-200),
                    150 + placementRandom.NextDouble()*Math.Max(1,h-245));
            else
            {
                int previous = shuffleMarker;
                do { shuffleMarker = placementRandom.Next(25,86); } while (shuffleMarker == previous);
                targetDwellWheel.SetReleaseMarker(shuffleMarker/100.0);
                Canvas.SetTop(shufflePuck, 250);
                levelTwoPower.Text = "SHOOT";
            }
            LayoutLevelTwo();
            levelTwoTarget.Visibility = Visibility.Visible;
            levelTwoStatus.Text = dwellStage == 3 ? "Shot " + (dwellTrial+1) + " of 10   ·   Score " + shuffleScore :
                dwellStage == 2 ? "Release and repeat  ·  " + (dwellTrial+1) + "/5" :
                (dwellStage == 0 ? "Hold and select" : "Cancel selection") + "  ·  " + (dwellTrial+1) + "/10";
            if (dwellStage == 3) DrawDwellRing(0);
        }
        private void DrawDwellRing(double progress)
        {
            Point center = levelTwoField.TransformToVisual(CursorOverlay).TransformPoint(dwellCenter);
            targetDwellWheel.PresentAt(center, progress);
        }
        private void ProcessLevelTwoSample(Point filtered, Point raw, DateTimeOffset now)
        {
            if (!dwellReady || puckStart != default(DateTimeOffset)) return;
            Point local = TransformToVisual(levelTwoField).TransformPoint(filtered);
            Point origin = levelTwoField.TransformToVisual(this).TransformPoint(dwellCenter);
            bool inside = AdaptiveHitTesting.ContainsCircle(local, dwellCenter, levelTwoTarget.Width, gazeProfile.HitBoxScale);
            if (dwellStage != 3) ObserveJitterAssistance(inside ? levelTwoTarget : null, raw, filtered, now);
            ProcessDwellInside(inside, now);
        }
        private void ProcessDwellInside(bool inside, DateTimeOffset now)
        {
            if (dwellLast != default(DateTimeOffset) && (now-dwellLast).TotalMilliseconds > 500)
            {
                ResetLevelTwoHold(); dwellFirst = default(DateTimeOffset); dwellNeedsAway = true;
            }
            dwellLast = now;
            if (dwellNeedsAway)
            {
                if (!inside) dwellNeedsAway = false;
                return;
            }
            if (inside)
            {
                dwellOutside = default(DateTimeOffset);
                if (dwellStart == default(DateTimeOffset))
                {
                    dwellStart = now;
                    if (dwellFirst == default(DateTimeOffset)) dwellFirst = now;
                }
                double ms = (now-dwellStart).TotalMilliseconds;
                if (dwellStage == 3)
                {
                    double phase = ms % 6000;
                    DrawDwellRing((phase <= 3000 ? phase : 6000-phase)/3000);
                    return;
                }
                double progress = ms / TrainingTargetMeasurement.TargetHoldMilliseconds;
                DrawDwellRing(progress);
                if (progress < 1) return;
                if (dwellStage == 1)
                {
                    if (dwellMeasured) { levelTwoStats.Add(3,0,1); levelTwoStats.Add(5,1,1); }
                    AdvanceDwellTrial();
                }
                else
                {
                    if (dwellMeasured)
                    {
                        levelTwoStats.Add(0,1,1); levelTwoStats.Add(2,0,1);
                        levelTwoStats.Add(1,(now-dwellFirst).TotalMilliseconds,1);
                        if (dwellStage == 2 && dwellRepeats > 0) levelTwoStats.Add(4,dwellRetry?0:1,1);
                    }
                    if (dwellStage == 2 && ++dwellRepeats < 3)
                    {
                        ResetLevelTwoHold(); dwellFirst = default(DateTimeOffset); dwellRetry = false; dwellNeedsAway = true;
                    }
                    else AdvanceDwellTrial();
                }
                return;
            }
            if (dwellStart == default(DateTimeOffset)) return;
            if (dwellOutside == default(DateTimeOffset)) dwellOutside = now;
            if ((now-dwellOutside).TotalMilliseconds < 120) return;
            double held = (dwellOutside-dwellStart).TotalMilliseconds;
            if (dwellStage == 3)
            {
                double phase = held % 6000;
                releasePower = (phase <= 3000 ? phase : 6000-phase)/30;
                ShootShufflePuck(now); return;
            }
            ResetLevelTwoHold();
            if (dwellStage == 1)
            {
                if (dwellMeasured) { levelTwoStats.Add(3,1,1); levelTwoStats.Add(5,0,1); }
                AdvanceDwellTrial();
            }
            else
            {
                dwellRetry = true;
                if (dwellMeasured) { levelTwoStats.Add(0,0,1); levelTwoStats.Add(2,1,1); }
            }
        }
        private void AdvanceDwellTrial()
        {
            dwellReady = false; ResetLevelTwoHold(); dwellRepeats = 0;
            dwellTrial++;
            if (dwellTrial < (dwellStage == 2 ? 5 : 10)) { PresentDwellTarget(); return; }
            if (dwellStage == 2)
            {
                if (dwellMeasured) { levelTwoStats.Complete(); trainingProgress.MarkCompleted(2); trainingReport.RecordCompletedRun(); }
                UpdateLevelBadges();
            }
            dwellStage++;
            BeginDwellStage();
        }
        private void ShootShufflePuck(DateTimeOffset now)
        {
            double error = releasePower-shuffleMarker, abs = Math.Abs(error);
            int points = abs <= 3 ? 3 : abs <= 7 ? 2 : abs <= 12 ? 1 : 0;
            shuffleScore += points;
            puckEnd = error > 12 ? -35 : points == 3 ? 22 : points == 2 ? 52 : points == 1 ? 82 : 145;
            puckStart = now; dwellReady = false; ResetLevelTwoHold();
            levelTwoTarget.Visibility = Visibility.Collapsed; levelTwoPower.Text = "";
            levelTwoStatus.Text = (points == 3 ? "Perfect!" : points == 2 ? "Great!" : points == 1 ? "Good!" : error > 0 ? "Too far" : "Too short") +
                "   ·   +" + points + "   ·   Score " + shuffleScore;
        }
        private void LevelTwoTick(object sender, object args)
        {
            if (currentScreen != AppScreen.LevelTwo || stopping || exitRequested) return;
            var now = DateTimeOffset.UtcNow;
            if (puckStart != default(DateTimeOffset))
            {
                double t = Math.Min(1,(now-puckStart).TotalMilliseconds/1400);
                Canvas.SetTop(shufflePuck, 250+(puckEnd-250)*(1-Math.Pow(1-t,2)));
                if (t < 1) return;
                if ((now-puckStart).TotalMilliseconds < 2200) return;
                puckStart = default(DateTimeOffset);
                if (++dwellTrial < 10) { PresentDwellTarget(); return; }
                levelTwoStats.SaveBest(shuffleScore);
                shuffleTable.Visibility = Visibility.Collapsed;
                levelTwoWords.Text = "Great job!\nScore: " + shuffleScore + " / 30\nPersonal best: " + levelTwoStats.Best;
                levelTwoWords.Visibility = Visibility.Visible;
                levelTwoStatus.Text = "ROUND COMPLETE";
                targetDwellWheel.SetReleaseMarker(null);
                return;
            }
            if (!dwellReady) return;
            if (!live) ProcessDwellInside(mouseInside,now);
            else if (dwellLast != default(DateTimeOffset) && (now-dwellLast).TotalMilliseconds > 500)
            {
                ResetLevelTwoHold(); dwellFirst = default(DateTimeOffset); dwellNeedsAway = true;
                if (dwellStage == 3) DrawDwellRing(0);
            }
        }
    }
}
