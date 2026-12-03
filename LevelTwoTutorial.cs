using System;
using System.Collections.Generic;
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
        private TextBlock levelTwoWords, levelTwoStatus, levelTwoPower, levelTwoHeading;
        private Viewbox levelTwoInstructionsView;
        private StackPanel shuffleDemoPanel;
        private SharedButtonDwellWheel shuffleDemoWheel;
        private TextBlock shuffleDemoCaption;
        private Canvas shuffleDemoEye;
        private Canvas shuffleDemoEyeLook;
        private double shuffleDemoPreviousEyeX;
        private DateTimeOffset shuffleDemoStarted;
        private const double ShuffleDemoMarker = .60;
        private Ellipse levelTwoTarget, shufflePuck, levelTwoBullseye;
        private const int LevelTwoHoldMilliseconds = 2000;
        private const int LevelTwoCancelMilliseconds = 1500;
        private const int LevelTwoRepeatMilliseconds = 1000;
        private const double LevelTwoRepeatDiameter = 160;
        private int CurrentDwellLimit { get { return dwellStage == 0 || dwellStage == 3 ? LevelTwoHoldMilliseconds : dwellStage == 1 ? LevelTwoCancelMilliseconds : LevelTwoRepeatMilliseconds; } }
        private const int LevelTwoGridCount = SpatialAccuracyMap.Rows * SpatialAccuracyMap.Columns;
        private readonly List<int> dwellCells = new List<int>();
        private readonly TrainingTargetMeasurement dwellTargetMeasurement = new TrainingTargetMeasurement(LevelTwoHoldMilliseconds);
        private readonly LevelOneTargetDiagnostics dwellTargetSkills = new LevelOneTargetDiagnostics("EyeGazeTrainer.LevelTwo.TargetSessions.2000ms.V1");
        private DateTimeOffset dwellNextAt, dwellShownAt, dwellRawStarted, dwellRawLast;
        private double? dwellArrival;
        private bool dwellTrialGap, dwellRawFailed, dwellRawComplete;
        private int dwellCell = -1;
        private Point? dwellPreviousCenter;
        private int dwellDirection;
        private DispatcherTimer levelTwoTimer;
        private int dwellStage, dwellTrial, shuffleScore, shuffleMarker;
        private readonly Queue<int> pendingDwellCells = new Queue<int>();
        private readonly HashSet<int> failedDwellCells = new HashSet<int>();
        private bool repeatReleased;
        private int DwellStageTargetCount { get { return dwellStage == 0 ? LevelTwoGridCount : dwellStage == 2 ? 15 : 10; } }
        private bool dwellReady, dwellNeedsAway, dwellRetry, mouseInside;
        private DateTimeOffset dwellStart, dwellFirst, dwellLast, dwellOutside, puckStart;
        // Acquisition ends at the beginning of a confirmed steady gaze, not
        // at selection. Measure raw native target entry and physical motion.
        private readonly DwellAcquisitionMeasurement dwellAcquisition = new DwellAcquisitionMeasurement();
        private sealed class DwellAcquisitionMeasurement
        {
            private const double StableMilliseconds = 150;
            private const double StableRadiusMm = 5;
            private const double MaximumGapMilliseconds = 300;
            private DateTimeOffset entered, stableStart, last;
            private Point anchor;
            private int stableSamples;
            private bool invalid;
            internal double? Milliseconds { get; private set; }

            internal void Reset()
            {
                entered = stableStart = last = default(DateTimeOffset);
                stableSamples = 0; invalid = false; Milliseconds = null;
            }

            internal void Observe(Point raw, bool inside, double unitsPerMm, DateTimeOffset now)
            {
                if (invalid) return;
                if (unitsPerMm <= 0 || double.IsNaN(unitsPerMm) || double.IsInfinity(unitsPerMm) ||
                    double.IsNaN(raw.X) || double.IsNaN(raw.Y) || double.IsInfinity(raw.X) || double.IsInfinity(raw.Y))
                {
                    invalid = true; Milliseconds = null; return;
                }
                if (last != default(DateTimeOffset) && (now-last).TotalMilliseconds > MaximumGapMilliseconds)
                {
                    invalid = true; Milliseconds = null; return;
                }
                last = now;
                if (!inside)
                {
                    // Preserve first entry within this attempt, but a later
                    // return must establish a new stable period.
                    stableStart = default(DateTimeOffset);
                    stableSamples = 0; Milliseconds = null; return;
                }
                if (entered == default(DateTimeOffset)) entered = now;
                if (Milliseconds.HasValue) return;
                double dx = raw.X-anchor.X, dy = raw.Y-anchor.Y;
                double radius = StableRadiusMm*unitsPerMm;
                if (stableStart == default(DateTimeOffset) || dx*dx+dy*dy > radius*radius)
                {
                    stableStart = now; anchor = raw; stableSamples = 1;
                }
                else stableSamples++;
                if (stableSamples >= 3 && (now-stableStart).TotalMilliseconds >= StableMilliseconds)
                    Milliseconds = Math.Max(0,(stableStart-entered).TotalMilliseconds);
            }
        }
        private DateTimeOffset dwellRearmOutside;
        private bool dwellRepeatReleasePending;
        private const int RepeatReturnStableMilliseconds = 150;
        private DateTimeOffset repeatReturnInside;
        private double releasePower, puckEnd;
        private bool shuffleRebound, shuffleImpactPlayed;
        private const double ShuffleBackWall = 8;
        private const double ShufflePuckDiameter = 28;
        private const double ShuffleZoneHeight = 60;
        private double shufflePerfectCenter;
        private Canvas shuffleScoringZones;
        private const double ShuffleReboundRetention = .65;
        // Full power travels to the rail and rebounds to the board midpoint.
        private const double ShuffleFullPowerTravel = ShufflePuckStart-ShuffleBackWall +
            (ShuffleBoardLength/2-ShuffleBackWall-ShufflePuckDiameter/2)/ShuffleReboundRetention;
        private const double ShuffleImpactMilliseconds = 900;
        private const double ShuffleReboundMilliseconds = 800;
        private const double ShuffleBoardWidth = 300, ShuffleBoardLength = 720;
        private const double ShufflePuckStart = 680;
        private const double ShuffleShootDiameter = 300;
        private bool shuffleSuccessPending, shuffleMistakePending;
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
            levelTwoHeading = new TextBlock { Style = (Style)Resources["InstructionTitleStyle"] };
            levelTwoWords = new TextBlock { Style = (Style)Resources["InstructionBodyStyle"] };
            var instructionsStack = new StackPanel { Width = 1100, Spacing = 22 };
            instructionsStack.Children.Add(levelTwoHeading);
            instructionsStack.Children.Add(levelTwoWords);
            var twoExampleHost = new Canvas { Width=440,Height=200,HorizontalAlignment=HorizontalAlignment.Center,Visibility=Visibility.Collapsed,IsHitTestVisible=false };
            instructionsStack.Children.Add(twoExampleHost);
            twoExample = new InstructionAnimation(twoExampleHost);
            BuildShuffleInstructionDemo();
            instructionsStack.Children.Add(shuffleDemoPanel);
            levelTwoInstructionsView = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                Margin = new Thickness(80,120,80,40), IsHitTestVisible = false, Child = instructionsStack,
                Visibility = Visibility.Collapsed };
            levelTwoPanel.Children.Add(levelTwoInstructionsView);
            levelTwoStatus = DwellText(23, Colors.Gold);
            levelTwoStatus.VerticalAlignment = VerticalAlignment.Top;
            levelTwoStatus.Margin = new Thickness(180,20,20,0);
            levelTwoPanel.Children.Add(levelTwoStatus);
            levelTwoTarget = new Ellipse { Width = 112, Height = 112, Fill = DwellBrush(Color.FromArgb(255,38,91,150)),
                Stroke = DwellBrush(Colors.Gold), StrokeThickness = 3, Visibility = Visibility.Collapsed };
            levelTwoField.Children.Add(levelTwoTarget);
            levelTwoBullseye = new Ellipse { Width = 14, Height = 14, Fill = DwellBrush(Colors.White), Stroke = DwellBrush(Color.FromArgb(255,13,37,59)), StrokeThickness = 2, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            levelTwoField.Children.Add(levelTwoBullseye);
            levelTwoPower = DwellText(15, Colors.White);
            levelTwoField.Children.Add(levelTwoPower);
            shuffleTable = new Canvas { Width = ShuffleBoardWidth, Height = ShuffleBoardLength, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            levelTwoField.Children.Insert(0, shuffleTable);
            var board = new Rectangle { Width = ShuffleBoardWidth, Height = ShuffleBoardLength, Fill = DwellBrush(Color.FromArgb(255,207,171,112)),
                Stroke = DwellBrush(Color.FromArgb(255,99,62,33)), StrokeThickness = 8 };
            shuffleTable.Children.Add(board);
            // Move the entire scoring group as one unit before each shot.
            shuffleScoringZones = new Canvas { Width = ShuffleBoardWidth, Height = 5*ShuffleZoneHeight, IsHitTestVisible = false };
            shuffleTable.Children.Add(shuffleScoringZones);
            for (int i = 0; i < 5; i++)
            {
                double top = i*ShuffleZoneHeight;
                int value = 3-Math.Abs(i-2);
                var band = new Rectangle { Width = ShuffleBoardWidth-18, Height = ShuffleZoneHeight,
                    Fill = DwellBrush(value == 3 ? Color.FromArgb(255,239,211,137) :
                        value == 2 ? Color.FromArgb(255,223,191,126) : Color.FromArgb(255,211,176,116)),
                    IsHitTestVisible = false };
                Canvas.SetLeft(band,9); Canvas.SetTop(band,top); shuffleScoringZones.Children.Add(band);
                var label = DwellText(24, Colors.Black); label.Text = value.ToString();
                Canvas.SetLeft(label, 22); Canvas.SetTop(label, top+13); shuffleScoringZones.Children.Add(label);
            }
            for (int i = 0; i <= 5; i++)
            {
                double y = i*ShuffleZoneHeight;
                var line = new Line { X1 = 9, X2 = ShuffleBoardWidth-9, Y1 = y, Y2 = y,
                    Stroke = DwellBrush(Colors.SaddleBrown), StrokeThickness = 2 };
                shuffleScoringZones.Children.Add(line);
            }
            shufflePuck = new Ellipse { Width = ShufflePuckDiameter, Height = ShufflePuckDiameter, Fill = DwellBrush(Colors.DodgerBlue), Stroke = DwellBrush(Colors.White), StrokeThickness = 2 };
            Canvas.SetLeft(shufflePuck, 136); shuffleTable.Children.Add(shufflePuck);
            levelTwoBack = new Button { Content = "BACK", Style = (Style)Resources["DangerGazeButton"], MinWidth = 155, MinHeight = 86,
                FontSize = 22, FontWeight = Windows.UI.Text.FontWeights.Bold, Padding = new Thickness(16,12,16,12),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20,16,0,0) };
            levelTwoBack.Click += OnBackToLevels;
            levelTwoPanel.Children.Add(levelTwoBack);
            levelTwoBackButtons = new[] { levelTwoBack };
            RootLayout.Children.Insert(RootLayout.Children.IndexOf(CursorOverlay), levelTwoPanel);
            levelTwoTarget.PointerEntered += (a,b) => { if (!live) mouseInside = true; };
            levelTwoTarget.PointerExited += (a,b) => { if (!live) mouseInside = false; };
            levelTwoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            levelTwoTimer.Tick += LevelTwoTick;
        }
        // Independent, non-interactive demonstration; never drives game state or diagnostics.
        private void BuildShuffleInstructionDemo()
        {
            shuffleDemoPanel = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center,
                Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            var canvas = new Canvas { Width = 350, Height = 240, IsHitTestVisible = false };
            var circle = new Ellipse { Width = 216, Height = 216,
                Fill = DwellBrush(Color.FromArgb(255,38,91,150)), Stroke = DwellBrush(Colors.Gold), StrokeThickness = 3 };
            Canvas.SetLeft(circle, 67); Canvas.SetTop(circle, 12); canvas.Children.Add(circle);
            var label = DwellText(32, Colors.White);
            label.Text = "SHOOT"; label.Width = 216;
            Canvas.SetLeft(label, 67); Canvas.SetTop(label, 98); canvas.Children.Add(label);
            shuffleDemoWheel = new SharedButtonDwellWheel(canvas);
            shuffleDemoWheel.SetVisualScale((216-24)/76.0);
            shuffleDemoWheel.SetReleaseMarker(ShuffleDemoMarker);
            // A high-contrast eyeball replaces the abstract gaze dot.
            shuffleDemoEye = new Canvas { Width = 36, Height = 24, IsHitTestVisible = false };
            var eyeWhite = new Ellipse { Width = 36, Height = 24, Fill = DwellBrush(Colors.White),
                Stroke = DwellBrush(Colors.Black), StrokeThickness = 1.5 };
            var iris = new Ellipse { Width = 16, Height = 16, Fill = DwellBrush(Colors.DodgerBlue),
                Stroke = DwellBrush(Color.FromArgb(255,13,37,59)), StrokeThickness = 1 };
            var pupil = new Ellipse { Width = 8, Height = 8, Fill = DwellBrush(Colors.Black) };
            var highlight = new Ellipse { Width = 3, Height = 3, Fill = DwellBrush(Colors.White) };
            shuffleDemoEye.Children.Add(eyeWhite);
            shuffleDemoEyeLook = new Canvas { Width=36, Height=24, IsHitTestVisible=false };
            Canvas.SetLeft(iris, 10); Canvas.SetTop(iris, 4); shuffleDemoEyeLook.Children.Add(iris);
            Canvas.SetLeft(pupil, 14); Canvas.SetTop(pupil, 8); shuffleDemoEyeLook.Children.Add(pupil);
            Canvas.SetLeft(highlight, 15); Canvas.SetTop(highlight, 8); shuffleDemoEyeLook.Children.Add(highlight);
            shuffleDemoEye.Children.Add(shuffleDemoEyeLook);
            Canvas.SetZIndex(shuffleDemoEye, 101);
            canvas.Children.Add(shuffleDemoEye);
            Canvas.SetTop(shuffleDemoEye, 108);
            shuffleDemoPanel.Children.Add(canvas);
            shuffleDemoCaption = DwellText(27, Colors.White);
            shuffleDemoPanel.Children.Add(shuffleDemoCaption);
        }
        private void StopShuffleInstructionDemo()
        {
            shuffleDemoStarted = default(DateTimeOffset);
            if (shuffleDemoPanel != null) shuffleDemoPanel.Visibility = Visibility.Collapsed;
            if (shuffleDemoWheel != null) shuffleDemoWheel.Hide();
        }
        private void StartShuffleInstructionDemo()
        {
            shuffleDemoStarted = DateTimeOffset.UtcNow;
            shuffleDemoPreviousEyeX = 310;
            shuffleDemoPanel.Visibility = Visibility.Visible;
            UpdateShuffleInstructionDemo(shuffleDemoStarted);
        }
        private void UpdateShuffleInstructionDemo(DateTimeOffset now)
        {
            if (shuffleDemoStarted == default(DateTimeOffset)) return;
            // Alternate release on the rising and falling sides of the actual
            // three-second triangular power cycle. Release holds at the marker.
            double elapsed = Math.Max(0,(now-shuffleDemoStarted).TotalMilliseconds);
            double cycle = elapsed % 11000;
            bool falling = cycle >= 4300;
            double local = falling ? cycle-4300 : cycle;
            double t = Math.Max(0,local-500);
            double releaseAt = falling ? 6000-3000*ShuffleDemoMarker : 3000*ShuffleDemoMarker;
            bool released = t >= releaseAt;
            double phase = Math.Min(t,releaseAt);
            double power = phase<=3000 ? phase/3000 : (6000-phase)/3000;
            shuffleDemoWheel.PresentAt(new Point(175,120), power);
            double eyeX = local < 500 ? 310-135*InstructionAnimation.Ease(local/500) :
                175+135*InstructionAnimation.Ease((t-releaseAt)/350);
            InstructionAnimation.Look(shuffleDemoEyeLook,eyeX-shuffleDemoPreviousEyeX,0);
            Canvas.SetLeft(shuffleDemoEye,eyeX-18);
            shuffleDemoPreviousEyeX=eyeX;
            string caption = local < 500 ? "LOOK AT SHOOT" : released ? "LOOK AWAY — PUCK RELEASED!" :
                falling && t>=3000 ? "KEEP LOOKING — RING EMPTYING" : "LOOK AT SHOOT — RING FILLING";
            if (shuffleDemoCaption.Text != caption) shuffleDemoCaption.Text = caption;
        }
        private void StartLevelTwo()
        {
            BuildLevelTwo();
            ShowScreen(AppScreen.LevelTwo);
            levelTwoStats.Begin();
            dwellCells.Clear();
            for (int i = 0; i < LevelTwoGridCount; i++) dwellCells.Add(i);
            for (int i = dwellCells.Count - 1; i > 0; i--) { int j = placementRandom.Next(i+1); int a = dwellCells[i]; dwellCells[i] = dwellCells[j]; dwellCells[j] = a; }
            dwellTargetSkills.BeginRound();
            dwellPreviousCenter = null; dwellNextAt = default(DateTimeOffset);
            dwellStage = 0; dwellTrial = 0; shuffleScore = 0; shuffleMarker = -1;
            levelTwoTimer.Start();
            // Start each replay with a fresh, noninteractive overview.
            dwellReady = false;
            ResetLevelTwoHold();
            targetDwellWheel.SetReleaseMarker(null);
            levelTwoTarget.Visibility = levelTwoBullseye.Visibility = Visibility.Collapsed;
            shuffleTable.Visibility = levelTwoStatus.Visibility = Visibility.Collapsed;
            levelTwoPower.Text = "";
            SetLevelTwoBackPosition(false);
            const string overview = "Welcome to Level 2. The goal is to gain control over when you make a selection. You will practice holding your gaze to select, looking away to cancel, and returning to select again. These skills help you make intentional choices and avoid unwanted selections in everyday eye-gaze applications.";
            ShowLevelTwoInstructions("LEVEL 2 — DWELL CONTROL", overview);
            twoExample.Start(InstructionAnimation.Mode.Repeat);
            NarrateSkippableInstruction(overview, AppScreen.LevelTwo, levelTwoBack, BeginDwellStage, 20000);
        }
        private void StopLevelTwo()
        {
            if (levelTwoTimer != null) levelTwoTimer.Stop();
            twoExample?.Stop();
            StopShuffleInstructionDemo();
            dwellReady = false; mouseInside = false; shuffleSuccessPending = shuffleMistakePending = false; puckStart = dwellNextAt = default(DateTimeOffset);
            dwellTargetMeasurement.CancelHold();
            ResetLevelTwoHold();
            if (targetDwellWheel != null) { targetDwellWheel.SetReleaseMarker(null); targetDwellWheel.SetVisualScale(1); }
            if (currentScreen == AppScreen.LevelTwo) StopLessonNarration();
        }
        private void ResetLevelTwoHold()
        {
            virtualTargetHold = null;
            dwellStart = dwellOutside = dwellLast = dwellRearmOutside = repeatReturnInside = default(DateTimeOffset);
            dwellRepeatReleasePending = false;
            dwellTargetMeasurement.CancelHold();
            dwellAcquisition.Reset();
            targetCoach.ResetHold();
            if (targetDwellWheel != null) targetDwellWheel.Hide();
        }
        private void InterruptLevelTwoTracking()
        {
            bool requiredRelease = dwellRepeatReleasePending;
            if (dwellStage == 0) dwellTrialGap = true;
            ResetLevelTwoHold();
            dwellFirst = default(DateTimeOffset);
            dwellNeedsAway = true;
            dwellRepeatReleasePending = requiredRelease;
            if (dwellStage == 2) repeatReleased = false;
        }
        private void ShowLevelTwoInstructions(string title, string words)
        {
            StopShuffleInstructionDemo();
            twoExample?.Stop();
            HideSessionProgress();
            SetLevelTwoBackPosition(false);
            levelTwoHeading.Text = title;
            levelTwoWords.Text = words;
            levelTwoInstructionsView.Visibility = Visibility.Visible;
            levelTwoStatus.Visibility = Visibility.Collapsed;
        }
        private void BeginDwellStage()
        {
            dwellReady = false; dwellTrial = 0;
            targetCoach.Begin();
            pendingDwellCells.Clear(); failedDwellCells.Clear(); repeatReleased = false;
            if (dwellStage != 3)
            {
                var order = new List<int>(dwellCells);
                for (int i = order.Count - 1; i > 0; i--) { int j = placementRandom.Next(i+1); int v = order[i]; order[i] = order[j]; order[j] = v; }
                for (int i = 0; i < DwellStageTargetCount; i++) pendingDwellCells.Enqueue(order[i]);
            }
            dwellFirst = default(DateTimeOffset); dwellRetry = false;
            ResetLevelTwoHold(); targetDwellWheel.SetReleaseMarker(null);
            levelTwoTarget.Visibility = levelTwoBullseye.Visibility = Visibility.Collapsed;
            levelTwoPower.Text = "";
            shuffleTable.Visibility = Visibility.Collapsed;
            // Each practice starts with its learning purpose and specific action.
            string[] prompts = {
                "This practice helps you develop steady gaze and complete longer selections across the entire screen. Look at the center of each of the 35 circles and hold your gaze for two seconds, until the timer fills. Take your time.",
                "This practice teaches you how to stop an unwanted selection before it happens. Look at the center of the circle until the timer begins, then look away before it fills. You have one and a half seconds before the selection completes.",
                "This practice teaches you to cancel a selection and then deliberately complete it. Look at the center of the circle until the timer starts, then look away before it fills. Return to the same circle and hold your gaze for one full second until it is selected. Complete this sequence at each of fifteen locations.",
                "Great job! On to shuffleboard. This bonus round lets you practice choosing exactly when to look away. Look at Shoot to build power. The ring fills and empties. The scoring area moves each turn. Look away when the ring reaches the yellow marker to release the puck into the middle three-point zone."
            };
            string[] titles = { "HOLD AND SELECT", "CANCEL A SELECTION", "RELEASE AND REPEAT", "SHUFFLEBOARD BONUS ROUND" };
            ShowLevelTwoInstructions(titles[dwellStage], prompts[dwellStage]);
            if (dwellStage == 3) StartShuffleInstructionDemo();
            else twoExample.Start(dwellStage == 0 ? InstructionAnimation.Mode.Hold : dwellStage == 1 ? InstructionAnimation.Mode.Cancel : InstructionAnimation.Mode.Repeat);
            levelTwoStatus.Text = "";
            NarrateSkippableInstruction(prompts[dwellStage], AppScreen.LevelTwo, levelTwoBack, () =>
            {
                StopShuffleInstructionDemo();
                twoExample.Stop();
                levelTwoInstructionsView.Visibility = Visibility.Collapsed;
                PlayPracticeStart();
                if (dwellStage == 3)
                {
                    shuffleTable.Visibility = Visibility.Visible;
                    levelTwoStatus.Visibility = Visibility.Visible;
                }
                PresentDwellTarget();
            }, 18000);
        }
        private void LayoutLevelTwo()
        {
            if (levelTwoField == null) return;
            double w = levelTwoField.ActualWidth, h = levelTwoField.ActualHeight;
            if (w < 240 || h < 240) return;
            if (dwellStage == 3)
            {
                // Two columns: long vertical board on the left, large Shoot
                // control on the right. Reserve the top for Back and score.
                double top = 112, availableHeight = Math.Max(1,h-top-24);
                double scale = Math.Min(availableHeight/ShuffleBoardLength, (w*.46-24)/ShuffleBoardWidth);
                scale = Math.Max(.05,scale);
                shuffleTable.RenderTransform = new ScaleTransform { ScaleX = scale, ScaleY = scale };
                Canvas.SetLeft(shuffleTable, w*.25-ShuffleBoardWidth*scale/2);
                Canvas.SetTop(shuffleTable, top+(availableHeight-ShuffleBoardLength*scale)/2);
                dwellCenter = new Point(w*.75, top+availableHeight/2);
            }
            else if (dwellStage == 0 && dwellCell >= 0)
            {
                int col = dwellCell % SpatialAccuracyMap.Columns, row = dwellCell / SpatialAccuracyMap.Columns;
                dwellCenter = new Point((col + .5)*w/SpatialAccuracyMap.Columns, (row + .5)*h/SpatialAccuracyMap.Rows);
                levelTwoStatus.VerticalAlignment = row == 0 ? VerticalAlignment.Bottom : VerticalAlignment.Top;
                levelTwoStatus.Margin = new Thickness(20,16,20,16);
            }
            else dwellCenter = new Point(Clamp(dwellCenter.X, 90, w-90), Clamp(dwellCenter.Y, 145, h-85));
            // Nominal 160 DIP; fit inside each grid cell on smaller displays.
            double size = dwellStage == 3 ? Math.Min(ShuffleShootDiameter, Math.Min(w*.44-30,h-166)) : dwellStage == 0 ?
                Math.Min(160, Math.Min(w/SpatialAccuracyMap.Columns, h/SpatialAccuracyMap.Rows)-12) :
                dwellStage == 2 ? Math.Min(LevelTwoRepeatDiameter, Math.Min(w-24, h-158)) : 112;
            size = Math.Max(24, size);
            // All three practice sessions share the same corner avoidance.
            // Include the visible radial dwell wheel and assisted hit region.
            double radius = Math.Max(size/2 + 8, Math.Max(46, size/2 * gazeProfile.HitBoxScale));
            double backWidth = Math.Max(levelTwoBack.ActualWidth, levelTwoBack.MinWidth);
            double backHeight = Math.Max(levelTwoBack.ActualHeight, levelTwoBack.MinHeight);
            bool overlapsLeft = dwellCenter.Y - radius < 16 + backHeight + 4 &&
                dwellCenter.X - radius < 20 + backWidth + 4;
            SetLevelTwoBackPosition(dwellStage != 3 &&
                levelTwoInstructionsView.Visibility != Visibility.Visible && overlapsLeft);
            levelTwoTarget.Width = levelTwoTarget.Height = size;
            Canvas.SetLeft(levelTwoTarget, dwellCenter.X-size/2); Canvas.SetTop(levelTwoTarget, dwellCenter.Y-size/2);
            Canvas.SetLeft(levelTwoBullseye, dwellCenter.X-7); Canvas.SetTop(levelTwoBullseye, dwellCenter.Y-7);
            levelTwoPower.Width = size;
            levelTwoPower.FontSize = dwellStage == 3 ? Math.Max(16,Math.Min(38,size*.15)) : 15;
            Canvas.SetLeft(levelTwoPower, dwellCenter.X-size/2);
            Canvas.SetTop(levelTwoPower, dwellCenter.Y-levelTwoPower.FontSize*.65);
            if (dwellStage == 3 && dwellReady && levelTwoTarget.Visibility == Visibility.Visible)
                targetDwellWheel.SetVisualScale(Math.Max(.5,(size-24)/76));
            gazeButtonBounds.Clear();
        }
        // Moving a control invalidates an in-progress gaze selection, even when its size is unchanged.
        private void SetLevelTwoBackPosition(bool right)
        {
            var alignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            if (levelTwoBack.HorizontalAlignment == alignment) return;
            levelTwoBack.HorizontalAlignment = alignment;
            levelTwoBack.Margin = right ? new Thickness(0,16,20,0) : new Thickness(20,16,0,0);
            gazeButtonBounds.Remove(levelTwoBack);
            if (gazeControlTarget == levelTwoBack)
            {
                gazeControlTarget = null; gazeControlTriggered = false; buttonDwellWheel.Hide();
            }
            requireLookAwayAfterNavigation = live;
            lastActivatedGazePosition = mostRecentRawGazePosition;
        }
        private void UpdateLevelTwoProgress()
        {
            if (dwellStage == 0) ShowSessionProgress(dwellTrial, LevelTwoGridCount);
            else if (dwellStage == 2) ShowSessionProgress(dwellTrial, 15);
            else ShowSessionProgress(dwellTrial, 10);
        }
        private void PresentDwellTarget()
        {
            ResetLevelTwoHold(); dwellFirst = default(DateTimeOffset); dwellRetry = false;
            dwellNeedsAway = true; dwellReady = true; mouseInside = false;
            UpdateLevelTwoProgress();
            double w = levelTwoField.ActualWidth, h = levelTwoField.ActualHeight;
            repeatReleased = false;
            if (dwellStage != 3)
            {
                if (pendingDwellCells.Count == 0) { dwellReady = false; return; }
                dwellCell = pendingDwellCells.Dequeue();
                int col = dwellCell % SpatialAccuracyMap.Columns, row = dwellCell / SpatialAccuracyMap.Columns;
                // Stable grid locations; retries revisit the exact same location.
                dwellCenter = new Point(90 + (w-180)*col/(SpatialAccuracyMap.Columns-1),
                    145 + (h-230)*row/(SpatialAccuracyMap.Rows-1));
            }
            else
            {
                int previous = shuffleMarker;
                // Choose only markers whose direct landing leaves all five bands on the board.
                do { shuffleMarker = placementRandom.Next(36,67); } while (shuffleMarker == previous);
                bool markerRebounds;
                shufflePerfectCenter = ShuffleRestingCenter(shuffleMarker, out markerRebounds);
                Canvas.SetTop(shuffleScoringZones, shufflePerfectCenter-2.5*ShuffleZoneHeight);
                targetDwellWheel.SetReleaseMarker(shuffleMarker/100.0);
                Canvas.SetTop(shufflePuck, ShufflePuckStart);
                levelTwoPower.Text = "SHOOT";
            }
            LayoutLevelTwo();
            levelTwoTarget.Visibility = Visibility.Visible;
            levelTwoBullseye.Visibility = dwellStage != 3 ? Visibility.Visible : Visibility.Collapsed;
            if (dwellStage == 0)
            {
                dwellShownAt = DateTimeOffset.UtcNow;
                dwellTargetMeasurement.BeginTarget(dwellShownAt);
                dwellArrival = null; dwellTrialGap = dwellRawFailed = dwellRawComplete = false;
                dwellRawStarted = dwellRawLast = default(DateTimeOffset);
                dwellDirection = -1;
                if (dwellPreviousCenter.HasValue)
                {
                    var prev = dwellPreviousCenter.Value;
                    dwellDirection = ((int)Math.Round(Math.Atan2(dwellCenter.Y-prev.Y, dwellCenter.X-prev.X)/(Math.PI/4))+8)%8;
                }
                dwellPreviousCenter = dwellCenter;
                // After the blank interval a newly presented target can start immediately.
                dwellNeedsAway = false;
            }
            else
            {
                levelTwoStatus.VerticalAlignment = VerticalAlignment.Top;
                levelTwoStatus.Margin = new Thickness(180,20,20,0);
            }
            levelTwoStatus.Text = dwellStage == 3 ? "Score " + shuffleScore : "";
            if (dwellStage == 3) DrawDwellRing(0);
        }
        private void DrawDwellRing(double progress)
        {
            Point center = levelTwoField.TransformToVisual(CursorOverlay).TransformPoint(dwellCenter);
            targetDwellWheel.SetVisualScale(dwellStage == 3 ? Math.Max(.5,(levelTwoTarget.Width-24)/76) : 1);
            targetDwellWheel.PresentAt(center, progress);
        }
        private void ProcessLevelTwoSample(Point filtered, Point raw, DateTimeOffset now)
        {
            if (!dwellReady || puckStart != default(DateTimeOffset)) return;
            Point local = TransformToVisual(levelTwoField).TransformPoint(filtered);
            Point origin = levelTwoField.TransformToVisual(this).TransformPoint(dwellCenter);
            bool inside = AdaptiveHitTesting.ContainsCircle(local, dwellCenter, levelTwoTarget.Width, gazeProfile.HitBoxScale);
            if (VirtualEligible && !dwellNeedsAway)
            {
                var kind = dwellStage == 1 || (dwellStage == 2 && !repeatReleased) ? VirtualGazeRecommendations.Kind.Cancel :
                    dwellStage == 3 ? VirtualGazeRecommendations.Kind.Release : VirtualGazeRecommendations.Kind.Target;
                int limit = CurrentDwellLimit;
                ObserveVirtual(ref virtualTargetHold,levelTwoTarget,kind,origin,levelTwoTarget.Width,true,filtered,now,limit,inside,raw);
            }
            if (dwellMeasured && !dwellNeedsAway && (dwellStage == 0 || (dwellStage == 2 && repeatReleased)))
            {
                Point rawLocal = TransformToVisual(levelTwoField).TransformPoint(raw);
                bool nativeInside = AdaptiveHitTesting.ContainsCircle(rawLocal,dwellCenter,levelTwoTarget.Width,1);
                dwellAcquisition.Observe(rawLocal,nativeInside && inside,displayScale.ViewUnitsPerMillimeter,now);
            }
            if (VirtualEligible && !dwellNeedsAway && dwellStage != 3)
                targetCoach.Observe(TransformToVisual(levelTwoField).TransformPoint(raw),now,inside);
            if (dwellStage == 0 && dwellMeasured) ObserveDwellTargetSkills(raw, local, inside, now);
            if (dwellStage != 3) ObserveJitterAssistance(inside ? levelTwoTarget : null, raw, filtered, now);
            ProcessDwellInside(inside, now);
        }
        private void ProcessDwellInside(bool inside, DateTimeOffset now)
        {
            if (dwellLast != default(DateTimeOffset) && (now-dwellLast).TotalMilliseconds > 500)
            {
                if (dwellStage == 0) dwellTrialGap = true;
                bool requiredRelease = dwellRepeatReleasePending;
                ResetLevelTwoHold(); dwellFirst = default(DateTimeOffset); dwellNeedsAway = true;
                dwellRepeatReleasePending = requiredRelease;
                if (dwellStage == 2) repeatReleased = false;
            }
            dwellLast = now;
            if (dwellNeedsAway)
            {
                // A completed repeat selection requires an intentional release.
                // Confirm outside gaze for 120 ms so a boundary flicker cannot
                // prematurely rearm the target and turn the release into a miss.
                if (dwellRepeatReleasePending)
                {
                    if (inside) dwellRearmOutside = default(DateTimeOffset);
                    else
                    {
                        if (dwellRearmOutside == default(DateTimeOffset)) dwellRearmOutside = now;
                        if ((now - dwellRearmOutside).TotalMilliseconds >= 120)
                        {
                            dwellRepeatReleasePending = false;
                            dwellNeedsAway = false;
                            dwellRearmOutside = default(DateTimeOffset);
                        }
                    }
                }
                else if (!inside) dwellNeedsAway = false;
                return;
            }
            if (inside)
            {
                dwellOutside = default(DateTimeOffset);
                // A brief pass back across the circle while looking away is
                // not a new deliberate selection. Require stable re-entry
                // before arming another repeat hold; credit that time to dwell.
                if (dwellStage == 2 && dwellStart == default(DateTimeOffset))
                {
                    if (repeatReturnInside == default(DateTimeOffset)) repeatReturnInside = now;
                    if ((now - repeatReturnInside).TotalMilliseconds < RepeatReturnStableMilliseconds) return;
                    dwellStart = repeatReturnInside;
                    if (dwellFirst == default(DateTimeOffset)) dwellFirst = dwellStart;
                }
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
                double progress = ms / CurrentDwellLimit;
                DrawDwellRing(progress);
                if (progress < 1) return;
                virtualGaze.Finish(ref virtualTargetHold,now,VirtualEligible);
                if (dwellStage == 1 || (dwellStage == 2 && !repeatReleased))
                {
                    PlayPracticeMistake();
                    if (dwellMeasured) { levelTwoStats.Add(3,0,1); levelTwoStats.Add(5,1,1); }
                    if (dwellStage == 2 && dwellMeasured) levelTwoStats.Add(4,0,1);
                    QueueFailedDwellTarget();
                }
                else
                {
                    PlayPracticeSuccess();
                    if (dwellMeasured)
                    {
                        levelTwoStats.Add(0,1,1); levelTwoStats.Add(2,0,1);
                        // No observation if raw gaze never established stability.
                        if (dwellAcquisition.Milliseconds.HasValue)
                            levelTwoStats.Add(1,dwellAcquisition.Milliseconds.Value,1);
                        if (dwellStage == 0) RecordDwellTargetSkills(now);
                        if (dwellStage == 2) levelTwoStats.Add(4,1,1);
                    }
                    int coachingKind = VirtualEligible ? targetCoach.Finish(dwellCenter,levelTwoTarget.Width/2,displayScale.ViewUnitsPerMillimeter,dwellTrial+1) : 0;
                    AdvanceDwellTrial(coachingKind);
                }
                return;
            }
            if (dwellStart == default(DateTimeOffset)) { repeatReturnInside = default(DateTimeOffset); return; }
            if (dwellOutside == default(DateTimeOffset)) dwellOutside = now;
            if ((now-dwellOutside).TotalMilliseconds < 120) return;
            double held = (dwellOutside-dwellStart).TotalMilliseconds;
            virtualGaze.Finish(ref virtualTargetHold,now,VirtualEligible && held>=150);
            if (dwellStage == 3)
            {
                double phase = held % 6000;
                releasePower = (phase <= 3000 ? phase : 6000-phase)/30;
                ShootShufflePuck(now); return;
            }
            int cancelCoaching = dwellStage == 1 && held >= 150 && held < LevelTwoCancelMilliseconds && VirtualEligible
                ? targetCoach.Finish(dwellCenter,levelTwoTarget.Width/2,displayScale.ViewUnitsPerMillimeter,dwellTrial+1) : 0;
            ResetLevelTwoHold();
            if (dwellStage == 2 && !repeatReleased && held >= RepeatReturnStableMilliseconds && held < LevelTwoRepeatMilliseconds)
            {
                // Correct first partial dwell and look-away. No sound and no progress yet.
                repeatReleased = true;
                dwellFirst = default(DateTimeOffset);
                if (dwellMeasured) { levelTwoStats.Add(3,1,1); levelTwoStats.Add(5,0,1); }
                return;
            }
            if (dwellStage == 1 && held >= 150 && held < LevelTwoCancelMilliseconds)
            {
                PlayPracticeSuccess();
                if (dwellMeasured) { levelTwoStats.Add(3,1,1); levelTwoStats.Add(5,0,1); }
                AdvanceDwellTrial(cancelCoaching);
            }
            else
            {
                if (held >= 150 || dwellStage == 2)
                {
                    PlayPracticeMistake();
                    if (dwellMeasured)
                    {
                        if (dwellStage == 1) levelTwoStats.Add(3,0,1);
                        else { levelTwoStats.Add(0,0,1); levelTwoStats.Add(2,1,1); }
                        if (dwellStage == 2) levelTwoStats.Add(4,0,1);
                    }
                    QueueFailedDwellTarget();
                }
                else dwellFirst = default(DateTimeOffset);
            }
        }
        private void QueueFailedDwellTarget()
        {
            failedDwellCells.Add(dwellCell);
            pendingDwellCells.Enqueue(dwellCell);
            ScheduleDwellTarget();
        }
        private void ScheduleDwellTarget()
        {
            dwellReady = false;
            ResetLevelTwoHold();
            repeatReleased = false;
            levelTwoTarget.Visibility = levelTwoBullseye.Visibility = Visibility.Collapsed;
            dwellNextAt = DateTimeOffset.UtcNow.AddMilliseconds(500);
        }
        private void AdvanceDwellTrial(int coachingKind = 0)
        {
            dwellReady = false; ResetLevelTwoHold();
            dwellTrial++;
            UpdateLevelTwoProgress();
            if (pendingDwellCells.Count > 0)
            {
                ScheduleDwellTarget();
                if (!SpeakTargetCoaching(coachingKind,dwellTrial,AppScreen.LevelTwo) && dwellStage == 0 && dwellTrial % 10 == 0 &&
                    targetCoach.CanPraise(dwellTrial) && lessonNarrationPlayer==null && lessonNarrationSynth==null)
                {
                    targetCoach.MarkPraise(dwellTrial);
                    _ = NarrateLessonAsync(ChooseEncouragement("L2-targets", "Nice work! Keep going at your own pace.", "Great progress! Focus on the center.", "You're doing well. Take your time."), AppScreen.LevelTwo, null);
                }
                return;
            }
            if (dwellStage == 0 && dwellMeasured) dwellTargetSkills.CompleteRound();
            // Every completed practice session gets one completion cue, irrespective of accuracy.
            PlayPracticeCompletion();
            if (dwellStage == 2)
            {
                if (dwellMeasured) { levelTwoStats.Complete(); trainingProgress.MarkCompleted(2); trainingReport.RecordCompletedRun(); }
                UpdateLevelBadges();
            }
            dwellStage++;
            BeginDwellStage();
        }
        // Separate comparable 2000 ms target sessions from Level 1's 500 ms rounds.
        // Raw gaze is retained only in the in-memory shared measurement helper.
        private void ObserveDwellTargetSkills(Point raw, Point filteredLocal, bool assistedInside, DateTimeOffset now)
        {
            Point rawLocal = TransformToVisual(levelTwoField).TransformPoint(raw);
            bool rawInside = AdaptiveHitTesting.ContainsCircle(rawLocal, dwellCenter, levelTwoTarget.Width, 1);
            if (dwellRawLast != default(DateTimeOffset) && (now-dwellRawLast).TotalMilliseconds > 300)
            {
                dwellTrialGap = true;
                dwellRawStarted = default(DateTimeOffset);
                dwellTargetMeasurement.CancelHold();
            }
            dwellRawLast = now;
            if (rawInside)
            {
                if (!dwellArrival.HasValue) dwellArrival = (now-dwellShownAt).TotalSeconds;
                if (dwellRawStarted == default(DateTimeOffset)) dwellRawStarted = now;
                if (!dwellRawFailed && (now-dwellRawStarted).TotalMilliseconds >= LevelTwoHoldMilliseconds) dwellRawComplete = true;
            }
            else
            {
                if (dwellRawStarted != default(DateTimeOffset) && (now-dwellRawStarted).TotalMilliseconds >= 150 && !dwellRawComplete) dwellRawFailed = true;
                dwellRawStarted = default(DateTimeOffset);
            }
            dwellTargetMeasurement.Observe(rawLocal, now, assistedInside && !dwellNeedsAway);
        }

        private void RecordDwellTargetSkills(DateTimeOffset now)
        {
            TargetPerformance performance = null;
            try { performance = dwellTargetMeasurement.Measure(dwellCenter, levelTwoTarget.Width/2, now); }
            catch (InvalidOperationException) { }
            double? jitter = performance != null && performance.JitterViewUnits.HasValue && displayScale != null
                ? (double?)displayScale.ToMillimeters(performance.JitterViewUnits.Value) : null;
            dwellTargetSkills.RecordTarget(dwellCell, dwellDirection, dwellTrialGap ? null : dwellArrival,
                !dwellTrialGap, dwellRawComplete && !failedDwellCells.Contains(dwellCell), performance, jitter);
            if (performance == null) return;
            // Precision and jitter are compatible shared observations. Do not
            // mix duration-dependent speed/hold scores into Level 1 history.
            Point center = levelTwoField.TransformToVisual(RootLayout).TransformPoint(dwellCenter);
            spatialAccuracy.Record(center, RootLayout.ActualWidth, RootLayout.ActualHeight, performance.Precision);
            RecordMeasuredJitter(center, performance);
            trainingReport.RecordAccuracy(performance.Precision);
            ApplyAdaptiveSmoothingAndRecord();
            UpdateAccuracyDisplay();
        }

        // Fixed power-to-distance model independent of scoring marker.
        // Power is proportional to initial speed; friction yields quadratic travel.
        private static double ShuffleRestingCenter(double power, out bool rebounds)
        {
            double fraction = Math.Max(0,Math.Min(100,power))/100.0;
            double startCenter = ShufflePuckStart+ShufflePuckDiameter/2;
            double railCenter = ShuffleBackWall+ShufflePuckDiameter/2;
            double idealCenter = startCenter-ShuffleFullPowerTravel*fraction*fraction;
            rebounds = idealCenter < railCenter;
            return rebounds ? Math.Min(startCenter,railCenter+(railCenter-idealCenter)*ShuffleReboundRetention) :
                Math.Max(railCenter,Math.Min(startCenter,idealCenter));
        }
        private void ShootShufflePuck(DateTimeOffset now)
        {
            // Dedicated launch cue replaces the standard selection click.
            shuffleImpactSound.Play();
            shuffleImpactPlayed = false;
            double error = releasePower-shuffleMarker;
            double restingCenter = ShuffleRestingCenter(releasePower,out shuffleRebound);
            puckEnd = restingCenter-ShufflePuckDiameter/2;
            // Score the actual resting puck center, not a preselected outcome.
            // On an exact shared boundary award the higher adjacent value.
            double offset = Math.Abs(restingCenter-shufflePerfectCenter);
            int points = offset <= ShuffleZoneHeight*.5 ? 3 :
                offset <= ShuffleZoneHeight*1.5 ? 2 :
                offset <= ShuffleZoneHeight*2.5 ? 1 : 0;
            shuffleScore += points;
            shuffleSuccessPending = points > 0;
            shuffleMistakePending = points == 0;
            puckStart = now; dwellReady = false; ResetLevelTwoHold();
            levelTwoTarget.Visibility = Visibility.Collapsed; levelTwoPower.Text = "";
            levelTwoStatus.Text = (shuffleRebound ? "Rebound" : points == 3 ? "Perfect!" : points == 2 ? "Great!" : points == 1 ? "Good!" : error > 0 ? "Too far" : "Too short") +
                "   ·   +" + points + "   ·   Score " + shuffleScore;
        }
        private void LevelTwoTick(object sender, object args)
        {
            if (currentScreen != AppScreen.LevelTwo || stopping || exitRequested) return;
            var now = DateTimeOffset.UtcNow;
            if (shuffleDemoStarted != default(DateTimeOffset))
            {
                UpdateShuffleInstructionDemo(now);
                return;
            }
            if (puckStart != default(DateTimeOffset))
            {
                double elapsed = Math.Max(0,(now-puckStart).TotalMilliseconds);
                double travelDuration = shuffleRebound ? ShuffleImpactMilliseconds+ShuffleReboundMilliseconds : 1400;
                double position;
                if (shuffleRebound && !shuffleImpactPlayed && elapsed >= ShuffleImpactMilliseconds)
                {
                    shuffleImpactPlayed = true;
                    shuffleImpactSound.Play();
                }
                if (shuffleRebound && elapsed < ShuffleImpactMilliseconds)
                {
                    double t = elapsed/ShuffleImpactMilliseconds;
                    // Decelerate on approach, but retain nonzero impact velocity.
                    position = ShufflePuckStart+(ShuffleBackWall-ShufflePuckStart)*(1.4*t-.4*t*t);
                }
                else if (shuffleRebound)
                {
                    double t = Math.Min(1,(elapsed-ShuffleImpactMilliseconds)/ShuffleReboundMilliseconds);
                    position = ShuffleBackWall+(puckEnd-ShuffleBackWall)*(1-Math.Pow(1-t,2));
                }
                else
                {
                    double t = Math.Min(1,elapsed/travelDuration);
                    position = ShufflePuckStart+(puckEnd-ShufflePuckStart)*(1-Math.Pow(1-t,2));
                }
                Canvas.SetTop(shufflePuck,position);
                if (elapsed < travelDuration) return;
                if (shuffleSuccessPending) { shuffleSuccessPending = false; PlayPracticeSuccess(); }
                if (shuffleMistakePending) { shuffleMistakePending = false; PlayPracticeMistake(); }
                if (elapsed < travelDuration+800) return;
                puckStart = default(DateTimeOffset);
                dwellTrial++;
                UpdateLevelTwoProgress();
                if (dwellTrial < 10) { PresentDwellTarget(); return; }
                levelTwoStats.SaveBest(shuffleScore);
                PlayPracticeCompletion();
                shuffleTable.Visibility = Visibility.Collapsed;
                ShowLevelTwoInstructions("ROUND COMPLETE", "Great job!\nScore: " + shuffleScore + " / 30\nPersonal best: " + levelTwoStats.Best);
                targetDwellWheel.SetReleaseMarker(null);
                targetDwellWheel.SetVisualScale(1);
                return;
            }
            if (dwellNextAt != default(DateTimeOffset) && now >= dwellNextAt)
            {
                dwellNextAt = default(DateTimeOffset); PresentDwellTarget();
            }
            if (!dwellReady) return;
            if (!live) ProcessDwellInside(mouseInside,now);
            else if (dwellLast != default(DateTimeOffset) && (now-dwellLast).TotalMilliseconds > 500)
            {
                bool requiredRelease = dwellRepeatReleasePending;
                ResetLevelTwoHold(); dwellFirst = default(DateTimeOffset); dwellNeedsAway = true;
                dwellRepeatReleasePending = requiredRelease;
                if (dwellStage == 2) repeatReleased = false;
                if (dwellStage == 3) DrawDwellRing(0);
            }
        }
    }
}
