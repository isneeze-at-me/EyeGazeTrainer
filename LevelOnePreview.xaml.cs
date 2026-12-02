// ============================================================================
// EyeGazeTrainer
// File: LevelOnePreview.xaml.cs
// Purpose: Coordinates training screens, direct gaze input, adaptive assistance, diagnostics, and native shutdown.
// ============================================================================

using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Input.Preview;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Media;
using Windows.UI;
using Windows.Media.Playback;
using Windows.Media.Core;
using Windows.Media.SpeechSynthesis;

namespace EyeGazeApiViability
{
    // Level 1: mouse-driven developer preview OR deliberately armed real gaze.
    // Warning: real gaze acquisition/release has caused TD Control loss of input.
    // This is NOT approved for independent or unattended use (issue #9).
    public sealed partial class LevelOnePreview : Page
    {
        private const double DotDiameter = 44;
        private DisplayScaleManager displayScale;
        private double targetDiameter;
        private double bullseyeDiameter;
        private double pendingReferenceWidth;
        private VirtualGazeRecommendations.Result lastSizeSuggestion;
        private bool displaySettingsVisible;
        private DispatcherTimer exampleBarTimer;
        private DateTimeOffset exampleBarStarted;
        private DisplayInformation displayInformation;
        private CoreCursor previousPointerCursor;
        private bool pointerCursorHidden;
        private Point lastDrawnGazeCursor = new Point(double.NaN, double.NaN);
        private bool lastDrawnGazeCursorWasLevelZero;
        private double TargetDiameter
        {
            get
            {
                // Keep the nominal 55 mm size unless a small view makes an
                // outer grid cell physically unreachable with that diameter.
                double w = TrainingCanvas.ActualWidth, h = TrainingCanvas.ActualHeight;
                if (w <= 0 || h <= 0) return targetDiameter;
                return Math.Min(targetDiameter, Math.Max(1, 2 *
                    (Math.Min(w / SpatialAccuracyMap.Columns, h / SpatialAccuracyMap.Rows) - 8)));
            }
        }
        private readonly MasterCursorSmoothingFilter cursorFilter = new MasterCursorSmoothingFilter();
        private readonly AdaptiveGazeProfile gazeProfile = new AdaptiveGazeProfile();
        // A completed round visits every cell of the existing full-screen map.
        private const int TargetsPerLevel = SpatialAccuracyMap.Rows * SpatialAccuracyMap.Columns;
        private const int InterTargetDelayMilliseconds = 500;
        private readonly LevelOneTargetDiagnostics levelOneDiagnostics = new LevelOneTargetDiagnostics("EyeGazeTrainer.LevelOne.TargetSessions.500ms.V1");
        private readonly List<int> remainingTargetCells = new List<int>();
        private readonly int[] plannedDirections = new int[8];
        private DispatcherTimer targetDelayTimer;
        private int targetCell = -1;
        private int targetDirection = -1;
        private DateTimeOffset targetShownAt, targetLastSampleAt;
        private double? targetArrivalSeconds;
        private bool targetTrialInterrupted;
        private int targetMisses;
        private readonly Queue<KeyValuePair<int, Point>> failedLevelOneTargets = new Queue<KeyValuePair<int, Point>>();
        private readonly HashSet<int> failedLevelOneCells = new HashSet<int>();
        private DateTimeOffset rawHoldStarted;
        private int rawHoldMisses;
        private bool rawFirstHoldCompleted;
        private bool backOnRight;
        private readonly Random placementRandom = new Random();
        // Shared fixed-target coaching. Persist only per-hold aggregate
        // center error and RMS spread, never raw gaze coordinates.
        private readonly TargetPracticeCoach targetCoach = new TargetPracticeCoach();
        private sealed class TargetPracticeCoach
        {
            private const string Key = "TargetPracticeCoach.V1";
            private const double SevereJitterMm = 20;
            private const double SevereCenterOffset = .75;
            private readonly List<double> offsets = new List<double>(), spreads = new List<double>();
            private readonly Queue<KeyValuePair<DateTimeOffset,Point>> samples = new Queue<KeyValuePair<DateTimeOffset,Point>>();
            private double centerLimit, jitterLimit;
            private int coached, lastCoach, lastPraise, centerStreak, jitterStreak;
            private DateTimeOffset lastSample;
            private bool invalid;
            internal TargetPracticeCoach()
            {
                try
                {
                    object value;
                    if (ApplicationData.Current.LocalSettings.Values.TryGetValue(Key,out value))
                        foreach (string row in Convert.ToString(value).Split(';'))
                        {
                            var parts=row.Split(',');
                            double a,b;
                            if(parts.Length==2 && double.TryParse(parts[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out a) &&
                                double.TryParse(parts[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out b) &&
                                a>=0 && a<=10 && b>=0 && b<=100)
                            { offsets.Add(a); spreads.Add(b); }
                        }
                } catch { }
            }
            private static double Percentile(List<double> data,double fraction)
            {
                var ordered=data.OrderBy(v=>v).ToArray();
                return ordered[(int)Math.Ceiling(ordered.Length*fraction)-1];
            }
            internal void Begin()
            {
                // Personalize within sensible bounds: habitual edge hits
                // must never redefine the edge as an acceptable center.
                // Use conservative defaults before the personal history exists.
                centerLimit=offsets.Count>=10?Math.Min(.50,Math.Max(.20,Percentile(offsets,.75)*1.25)):.50;
                // Below the severe threshold, compare against the learner's
                // prior performance rather than enforcing a fixed 5 mm ceiling.
                jitterLimit=spreads.Count>=10?Math.Max(1,Percentile(spreads,.75)*1.25):double.PositiveInfinity;
                coached=0; lastCoach=lastPraise=-100; centerStreak=jitterStreak=0;
                ResetHold();
            }
            internal void ResetHold()
            { samples.Clear(); lastSample=default(DateTimeOffset); invalid=false; }
            internal void Observe(Point raw,DateTimeOffset now,bool inside)
            {
                if(double.IsNaN(raw.X)||double.IsNaN(raw.Y)||double.IsInfinity(raw.X)||double.IsInfinity(raw.Y))
                { samples.Clear(); invalid=true; lastSample=default(DateTimeOffset); return; }
                if(lastSample!=default(DateTimeOffset)&&(now-lastSample).TotalMilliseconds>300)
                { samples.Clear(); invalid=true; }
                lastSample=now;
                if(!inside) return; // retain the final inside window for cancellation drills
                // A fresh valid window can recover after a gap; never bridge
                // interrupted samples or permanently silence the whole target.
                if(invalid) { samples.Clear(); invalid=false; }
                samples.Enqueue(new KeyValuePair<DateTimeOffset,Point>(now,raw));
                while(samples.Count>120 || (now-samples.Peek().Key).TotalMilliseconds>300) samples.Dequeue();
            }
            internal int Finish(Point center,double radius,double unitsPerMm,int completedCount)
            {
                if(invalid || radius<=0 || unitsPerMm<=0 || samples.Count<3 ||
                    (samples.Last().Key-samples.Peek().Key).TotalMilliseconds<100)
                { centerStreak=jitterStreak=0; return 0; }
                double x=samples.Average(p=>p.Value.X), y=samples.Average(p=>p.Value.Y);
                double dx=x-center.X,dy=y-center.Y;
                double offset=Math.Sqrt(dx*dx+dy*dy)/radius;
                double jitter=Math.Sqrt(samples.Average(p=>(p.Value.X-x)*(p.Value.X-x)+(p.Value.Y-y)*(p.Value.Y-y)))/unitsPerMm;
                if(offset>10 || jitter>100) { centerStreak=jitterStreak=0; return 0; }
                // A pronounced edge hit warrants immediate guidance, while
                // smaller deviations still need two consecutive observations.
                bool obviousEdge=offset>=SevereCenterOffset;
                bool severeJitter=jitter>SevereJitterMm;
                centerStreak=offset>centerLimit?centerStreak+1:0;
                jitterStreak=jitter>jitterLimit?jitterStreak+1:0;
                offsets.Add(offset); spreads.Add(jitter);
                while(offsets.Count>120) { offsets.RemoveAt(0); spreads.RemoveAt(0); }
                try
                {
                    var culture=System.Globalization.CultureInfo.InvariantCulture;
                    ApplicationData.Current.LocalSettings.Values[Key]=string.Join(";",offsets.Select((v,k)=>v.ToString("0.000",culture)+","+spreads[k].ToString("0.000",culture)));
                } catch { }
                // Severe errors bypass only the session cap, never the
                // spacing or narration rules. Ordinary feedback stays capped.
                if(completedCount-lastCoach<6 || completedCount-lastPraise<3) return 0;
                bool severe=obviousEdge||severeJitter;
                if(coached>=2 && !severe) return 0;
                bool centerCue=obviousEdge||(coached<2 && centerStreak>=2);
                bool jitterCue=severeJitter||(coached<2 && jitterStreak>=2);
                return centerCue && jitterCue ? 3 : centerCue ? 1 : jitterCue ? 2 : 0;
            }
            internal void MarkCoach(int count)
            { coached++; lastCoach=count; centerStreak=jitterStreak=0; }
            internal bool CanPraise(int count) { return count-lastCoach>=3; }
            internal void MarkPraise(int count) { lastPraise=count; }
        }
        private bool SpeakTargetCoaching(int kind,int count,AppScreen screen)
        {
            if(kind==0 || lessonNarrationPlayer!=null || lessonNarrationSynth!=null) return false;
            string words=kind==1?ChooseEncouragement("Target-center",
                "Try looking directly at the small center dot.",
                "On the next circle, aim your gaze toward the center.",
                "Bring your focus gently to the middle of the target."):
                kind==2?ChooseEncouragement("Target-steady",
                "Try keeping your gaze steady while you hold.",
                "Relax and keep your eyes comfortably on one spot.",
                "Take your time and hold your gaze as steadily as you can."):
                ChooseEncouragement("Target-both",
                "Aim for the center dot and hold your gaze steady.",
                "Try focusing on the middle and keeping your eyes still.",
                "Take your time, look at the center, and maintain a steady gaze.");
            targetCoach.MarkCoach(count);
            _=NarrateLessonAsync(words,screen,null);
            return true;
        }
        private readonly Random encouragementRandom = new Random();
        private readonly Dictionary<string, int> lastEncouragement = new Dictionary<string, int>();

        // Draw a variant other than the previous one for this specific prompt.
        // Separate random state avoids changing the target-placement sequence.
        private string ChooseEncouragement(string key, params string[] options)
        {
            int last;
            int index;
            if (lastEncouragement.TryGetValue(key, out last) && options.Length > 1)
            {
                index = encouragementRandom.Next(options.Length - 1);
                if (index >= last) index++;
            }
            else index = encouragementRandom.Next(options.Length);
            lastEncouragement[key] = index;
            return options[index];
        }
        private readonly VirtualGazeRecommendations virtualGaze = new VirtualGazeRecommendations();
        private VirtualGazeRecommendations.Hold virtualButtonHold, virtualTargetHold;
        private bool VirtualEligible { get { return live && !mouseOnlyFallback && (Application.Current as App)?.IsolationMode == null && displayScale != null; } }
        private void ObserveVirtual(ref VirtualGazeRecommendations.Hold hold, object key, VirtualGazeRecommendations.Kind kind,
            Point center, double size, bool circle, Point gaze, DateTimeOffset now, int limit, bool inside, Point? rawGaze = null)
        {
            if (!VirtualEligible) { hold=null; return; }
            virtualGaze.Observe(ref hold,key,kind,center,size,circle,displayScale.ViewUnitsPerMillimeter,
                RootLayout.ActualWidth,RootLayout.ActualHeight,gaze,now,limit,inside,rawGaze);
        }
        private readonly TrainingProgress trainingProgress = new TrainingProgress();
        private readonly TrainingReport trainingReport = new TrainingReport();
        private readonly DwellRecommendation dwellRecommendation = new DwellRecommendation();
        private DispatcherTimer practiceTimer;
        private DateTimeOffset lastPracticeTick;
        private readonly SpatialAccuracyMap spatialAccuracy = new SpatialAccuracyMap();
        private readonly SpatialJitterMap spatialJitter = new SpatialJitterMap();
        private readonly TextBlock[,] accuracyCells =
            new TextBlock[SpatialAccuracyMap.Rows, SpatialAccuracyMap.Columns];
        private readonly TextBlock[,] jitterCells =
            new TextBlock[SpatialJitterMap.Rows, SpatialJitterMap.Columns];
        private readonly Border[,] accuracyCellBorders =
            new Border[SpatialAccuracyMap.Rows, SpatialAccuracyMap.Columns];
        private readonly Border[,] jitterCellBorders =
            new Border[SpatialJitterMap.Rows, SpatialJitterMap.Columns];
        // Cache laid-out button rectangles, invalidated on screen/layout changes.
        // Do not cache disabled/hidden state, which can change independently.
        private readonly Dictionary<Button, Rect> gazeButtonBounds =
            new Dictionary<Button, Rect>();
        private Button[] diagnosticsButtons;
        private Button[] diagnosticsSkillsButtons;
        private Button[] diagnosticsSessionsButtons;
        private bool therapistExportInProgress;
        private DispatcherTimer therapistExportConfirmationTimer;
        private static readonly string[] TherapistSkillCategoryNames =
            { "Targets", "Dwell", "Tracking", "Endurance", "Function", "Navigation" };
        private Button[] skillCategoryButtons;
        private Button directionalDetailsButton;
        private StackPanel directionalSummaryPanel;
        private Viewbox directionalGraphic;
        private Canvas directionalCanvas;
        private bool directionalDetailsVisible;
        private int selectedSkillCategory;
        private readonly TextBlock[] skillMetricNames = new TextBlock[6];
        private readonly TextBlock[] skillMetricValues = new TextBlock[6];
        private readonly TextBlock[] skillMetricStatuses = new TextBlock[6];
        private readonly TextBlock[] skillMetricDetails = new TextBlock[6];
        // These are explicitly NOT measured yet. Values must remain NA
        // until validated event-based statistics are implemented.
        private static readonly string[][] SkillMetrics =
        {
            new[]
            {
                "Target acquisition time|Median time to first native gaze hit; excludes dwell",
                "Target precision|Mean raw settled center-accuracy score",
                "Target stability|Median raw settled RMS gaze spread (estimated mm)",
                "First-attempt success|Native first hold completed before assisted selection; gaps excluded",
                "Directional control|Mean native first-hold success across measured directions",
                "Spatial reach|Unique cells reached by native gaze out of 35"
            },
            new[]
            {
                "Dwell completion rate|Completed intentional holds divided by attempts",
                "Average dwell acquisition time|Target entry to onset of confirmed steady gaze; excludes required dwell duration",
                "Premature dwell reset rate|Unintentional interrupted holds divided by attempts",
                "Dwell cancellation accuracy|Successful deliberate cancellations divided by cancellation attempts",
                "Reactivation success rate|First-attempt success after deliberate look-away",
                "Unintended activation rate|Activations during explicit cancellation trials"
            },
            new[]
            {
                "Tracking availability|Percent of requested practice time with valid gaze data",
                "Tracking interruptions|Distinct valid-to-invalid tracking transitions",
                "Longest tracking gap|Longest interval without valid gaze data",
                "Tracking recovery time|Time from detected loss until reliable tracking resumes",
                "Lost tracking by region|Locations associated with repeated tracking interruptions",
                "Tracker response latency|Measured delay to first reliable gaze signal"
            },
            new[]
            {
                "Early versus late accuracy|Comparable task accuracy at start and end of session",
                "Early versus late speed|Comparable target acquisition times during the session",
                "Early versus late jitter|Change in raw-gaze spread during equivalent tasks",
                "Rest breaks|Rest frequency, timing and time spent resting",
                "User-reported fatigue|Optional self-rating, never inferred from tracker jitter",
                "Best session conditions|Comparisons by posture, lighting and screen placement"
            },
            new[]
            {
                "Minimum reliable target size|Smallest consistently selectable target with trial counts",
                "Minimum reliable spacing|Closest reliably selectable adjacent targets",
                "Effective selections per minute|Correct useful selections accounting for corrections",
                "Functional task completion|Independent completion of practical communication tasks",
                "Independent navigation|Successful Back, menu, recovery and exit use",
                "Configuration and effort|Dwell duration, smoothing, hitbox size and effort rating"
            },
            new[]
            {
                "Menu navigation accuracy|Correct selections across independently navigated menus",
                "Back navigation success|Successful returns without assistance",
                "Task sequence completion|Independent completion of guided multi-step tasks",
                "Recovery from mistakes|Correcting mistaken selections and continuing",
                "Navigation efficiency|Time and selections to reach intended destination",
                "Independent exit reliability|Successful completion of the safe exit sequence"
            }
        };
        private Point targetPosition;
        private Point previousTargetPosition;
        private bool hasPreviousTargetPosition;
        private enum AppScreen { Menu, Levels, Lesson, Bonus, Settings, Diagnostics, LevelZero, LevelTwo }
        private enum DiagnosticsTab { Overview, Skills, Maps, Sessions }
        private DiagnosticsTab selectedDiagnosticsTab = DiagnosticsTab.Overview;
        private AppScreen currentScreen = AppScreen.Menu;

        private GazeDeviceWatcherPreview watcher;
        private GazeInputSourcePreview gazeSource;
        private bool live;
        private bool stopping;
        private bool watcherStarted;
        private bool gazeSubscribed;
        private int cleanupStage;
        private DispatcherTimer cleanupTimer;
        private DispatcherTimer bonusTransitionTimer;
        private DispatcherTimer bonusQuestionTimer;
        private DateTimeOffset lastValidGazeSampleAt;
        private DateTimeOffset bonusTimerLastTick;
        private double bonusTimerSecondsRemaining;
        private readonly TriviaQuestionBank triviaBank = new TriviaQuestionBank();
        private readonly TrainingTargetMeasurement bonusButtonMeasurement = new TrainingTargetMeasurement();
        private TriviaQuestion currentTriviaQuestion;
        private int triviaAnswered;
        private int triviaCorrect;
        private bool triviaAwaitingAnswer;
        private bool triviaFinishing;
        private bool triviaLoading;
        private bool lessonIntroActive;
        private MediaPlayer lessonNarrationPlayer;
        private SpeechSynthesizer lessonNarrationSynth;
        private SpeechSynthesisStream lessonNarrationStream;
        private TaskCompletionSource<bool> lessonNarrationCompletion;
        private int lessonNarrationVersion;
        private bool bonusIntroActive;
        private string tracePath;
        private int targetIndex = -1;
        private const int LevelOneTargetHoldMilliseconds = 500;
        private readonly TrainingTargetMeasurement targetMeasurement = new TrainingTargetMeasurement(LevelOneTargetHoldMilliseconds);
        private bool completed;
        private bool exitRequested;
        private DispatcherTimer isolationTimer;
        private bool isolationSampleSeen;
        private bool directGazeAttempted;
        private bool directTrackingInterrupted;
        private bool autoStartAttempted;
        private volatile bool trackerSeenDuringEnumeration;
        private bool trackerEnumerationFinished;
        private bool mouseOnlyFallback;
        private DispatcherTimer noTrackerNoticeTimer;
        private DispatcherTimer startupSplashTimer;
        private DispatcherTimer startupDiscoveryTimer;
        private bool startupSplashCompleted;
        private bool startupRouted;
        private const int StartupSplashDurationSeconds = 3;
        private const int StartupDiscoveryTimeoutSeconds = 5;
        private Button gazeControlTarget;
        private SharedButtonDwellWheel buttonDwellWheel;
        private SharedButtonDwellWheel targetDwellWheel;
        private Button[] menuButtons;
        private Button[] levelsButtons;
        private Button[] lessonButtons;
        private Button[] bonusButtons;
        private Button[] bonusBackOnlyButtons;
        private readonly Button[] noGazeButtons = new Button[0];
        private Button[] levelZeroContinueButtons;
        private Button[] levelZeroBackButtons;
        private Button[] displayButtons;
        private Button[] allLevelButtons;
        private DateTimeOffset gazeControlEnteredAt;
        private DateTimeOffset lastGazeAt;
        private bool gazeControlTriggered;
        private bool requireLookAwayAfterNavigation;
        private Point lastActivatedGazePosition;
        private Point mostRecentRawGazePosition;
        // A deliberate movement avoids requiring a tiny gap between
        // buttons that consume almost the entire screen.
        private const double NavigationRearmDistance = 65.0;
        private static readonly TimeSpan ControlDwell = TimeSpan.FromMilliseconds(1500);

        // Initialize persistent training models, visual controls and lifecycle callbacks.
        private readonly ButtonSelectionSound selectionSound = new ButtonSelectionSound();
        private readonly ButtonSelectionSound successSound = new ButtonSelectionSound("PracticeSuccess.mp3");
        private readonly ButtonSelectionSound mistakeSound = new ButtonSelectionSound("PracticeMiss.mp3");
        private readonly ButtonSelectionSound practiceStartSound = new ButtonSelectionSound("PracticeStart.mp3");
        private readonly ButtonSelectionSound completionSound = new ButtonSelectionSound("PracticeComplete.mp3");
        private readonly ButtonSelectionSound shuffleImpactSound = new ButtonSelectionSound("ShuffleImpact.mp3");
        // Future lessons and games call once at their actual completion, not on Back or an abandoned round.
        private void PlayPracticeCompletion()
        {
            if (stopping || exitRequested) return;
            practiceStartSound.Stop();
            successSound.Stop();
            mistakeSound.Stop();
            completionSound.Play();
        }
        // Future exercises call once after their instructions, not once per trial.
        private void PlayPracticeStart() { if (!stopping && !exitRequested) practiceStartSound.Play(); }
        // Future practices call this once for an explicitly confirmed mistake or miss.
        private void PlayPracticeMistake() { mistakeSound.Play(); }
        // All present and future practices call this at confirmed success, never on a timer-only skip.
        private void PlayPracticeSuccess() { successSound.Play(); }
        private async Task PlayTriviaOutcomeAsync(bool correct)
        {
            // Let the short button click finish before rewarding the correct answer.
            await Task.Delay(160);
            if (currentScreen == AppScreen.Bonus && !stopping && !exitRequested)
            {
                if (correct) PlayPracticeSuccess(); else PlayPracticeMistake();
            }
        }
        private readonly HashSet<Button> soundButtons = new HashSet<Button>();

        // Register real buttons (including dynamically built future controls).
        // Native clicks and the direct-gaze dispatcher are separate activation paths.
        private void RegisterButtonSounds(DependencyObject root)
        {
            if (root == null) return;
            var button = root as Button;
            if (button != null)
            {
                if (soundButtons.Add(button)) button.Click += OnNativeButtonSound;
                return; // do not walk control-template children
            }
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++) RegisterButtonSounds(VisualTreeHelper.GetChild(root,i));
        }
        private void OnNativeButtonSound(object sender, RoutedEventArgs e)
        {
            selectionSound.Play();
        }
        private void ReleaseButtonSounds()
        {
            foreach (var button in soundButtons) button.Click -= OnNativeButtonSound;
            soundButtons.Clear(); selectionSound.Dispose(); successSound.Dispose(); mistakeSound.Dispose(); practiceStartSound.Dispose(); completionSound.Dispose(); shuffleImpactSound.Dispose();
        }

        public LevelOnePreview()
        {
            InitializeComponent();
            buttonDwellWheel = new SharedButtonDwellWheel(CursorOverlay);
            // Training targets and gaze buttons share the exact same radial
            // wheel implementation, while retaining independent progress.
            targetDwellWheel = new SharedButtonDwellWheel(CursorOverlay);
            menuButtons = new[] { LevelsMenuButton, TdControlMenuButton,
                                  DiagnosticsMenuButton, SettingsMenuButton, ExitButton };
            diagnosticsButtons = new[] { DiagnosticsBackButton,
                DiagnosticsOverviewTabButton, DiagnosticsSkillsTabButton,
                DiagnosticsMapsTabButton, DiagnosticsSessionsTabButton };
            diagnosticsSessionsButtons = new[] { DiagnosticsBackButton,
                DiagnosticsOverviewTabButton, DiagnosticsSkillsTabButton,
                DiagnosticsMapsTabButton, DiagnosticsSessionsTabButton,
                TherapistExportButton };
            skillCategoryButtons = new[] { SkillsIntroButton, SkillsTargetsButton, SkillsDwellButton,
                SkillsTrackingButton, SkillsEnduranceButton, SkillsFunctionButton };
            diagnosticsSkillsButtons = new[] { DiagnosticsBackButton,
                DiagnosticsOverviewTabButton, DiagnosticsSkillsTabButton,
                DiagnosticsMapsTabButton, DiagnosticsSessionsTabButton,
                SkillsIntroButton, SkillsTargetsButton, SkillsDwellButton, SkillsTrackingButton,
                SkillsEnduranceButton, SkillsFunctionButton };
            BuildDiagnosticGrids();
            BuildSkillsGrid();
            diagnosticsSkillsButtons = diagnosticsSkillsButtons.Concat(new[] { directionalDetailsButton }).ToArray();
            SelectSkillsCategory(0);
            allLevelButtons = new[] { LevelOneButton, LevelTwoButton,
                LevelThreeButton, LevelFourButton, LevelFiveButton, LevelSixButton };
            levelsButtons = new[] { LevelZeroReplayButton, LevelOneButton,
                LevelTwoButton, LevelThreeButton, LevelFourButton, LevelFiveButton,
                LevelSixButton, LevelsBackButton };
            lessonButtons = new[] { LessonBackButton };
            levelZeroContinueButtons = new[] { LevelZeroContinueButton, LevelZeroBackButton };
            levelZeroBackButtons = new[] { LevelZeroBackButton };
            bonusButtons = new[] { BonusBackButton, BonusTrueButton, BonusFalseButton };
            bonusBackOnlyButtons = new[] { BonusBackButton };
            displayButtons = new[] { ShorterButton, LongerButton, ResetDpiButton, SettingsExitButton };
            displayScale = new DisplayScaleManager();
            MinimumButtonSizeGraphic.SizeChanged += (sender, args) =>
            {
                if (lastSizeSuggestion != null) RenderMinimumButtonSizeGraphic(lastSizeSuggestion);
            };
            ApplyDisplaySizes();
            displayInformation = DisplayInformation.GetForCurrentView();
            displayInformation.DpiChanged += OnDisplayDpiChanged;
            UpdateAccuracyDisplay();
            UpdateLevelBadges();
            // Do not show Level 0 or open the tracker before the full-screen
            // branding has been displayed. The splash overlays this page.
            ShowScreen(AppScreen.Menu);
            StartupSplashPanel.Visibility = Visibility.Visible;
            practiceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            practiceTimer.Tick += OnPracticeTimerTick;
            lastPracticeTick = DateTimeOffset.UtcNow;
            practiceTimer.Start();
            RootLayout.SizeChanged += OnGazeLayoutSizeChanged;
            SessionProgressBar.SizeChanged += (sender, args) => RenderSessionProgress();
            Window.Current.Activated += OnTrainerWindowActivated;
            Loaded += OnPageLoaded;
        }

        // Startup and input acquisition ===
        // Select normal watcher-free startup or the explicitly requested isolation mode.
        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            selectionSound.Prepare();
            successSound.Prepare();
            mistakeSound.Prepare();
            practiceStartSound.Prepare();
            completionSound.Prepare();
            shuffleImpactSound.Prepare();
            RegisterButtonSounds(RootLayout);
            // Normal startup uses direct gaze events, never a device watcher.
            // The legacy watcher is retained only in explicitly selected isolation tests.
            var mode = (Application.Current as App)?.IsolationMode;
            if (mode != null && mode != "A" && isolationTimer == null && !autoStartAttempted)
            {
                isolationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                isolationTimer.Tick += OnIsolationElapsed;
                isolationTimer.Start();
                Trace("ISOLATION " + mode + ": automatic exit scheduled");
            }
            if (!autoStartAttempted)
            {
                autoStartAttempted = true;
                if (mode == "D")
                {
                    Trace("ISOLATION D: no gaze API calls");
                    startupSplashCompleted = true;
                    startupRouted = true;
                    StartupSplashPanel.Visibility = Visibility.Collapsed;
                    ShowScreen(AppScreen.Menu);
                    return;
                }
                if (mode == "H" || mode == "I")
                {
                    startupSplashCompleted = true;
                    startupRouted = true;
                    StartupSplashPanel.Visibility = Visibility.Collapsed;
                    ShowScreen(AppScreen.Menu);
                    StartDirectGazeIsolation(mode);
                    return;
                }
                if (mode == null) TryStartDirectGaze();
                else OnEnableLive(null, null);
            }
            if (mode == "D" || mode == "H" || mode == "I") return;
            if (startupSplashCompleted || startupSplashTimer != null) return;
            startupSplashTimer = new DispatcherTimer
                { Interval = TimeSpan.FromSeconds(StartupSplashDurationSeconds) };
            startupSplashTimer.Tick += OnStartupSplashElapsed;
            startupSplashTimer.Start();
        }

        // Reapply the page-specific pointer policy whenever the UWP window
        // becomes active. A mouse click can activate the app for the first
        // time; that should not be required to establish its cursor state.
        // Reapply the trainer-local pointer policy when the window regains activation.
        private void OnTrainerWindowActivated(object sender,
            WindowActivatedEventArgs args)
        {
            if (exitRequested || stopping || mouseOnlyFallback || !trackerSeenDuringEnumeration) return;
            if (args.WindowActivationState == CoreWindowActivationState.Deactivated)
                return;
            var mode = (Application.Current as App)?.IsolationMode;
            if (mode == "D" || mode == "E" || mode == "F" || mode == "G" || mode == "H" || mode == "I") return;
            HideWindowsPointerCursor();
            try
            {
                Trace("Window activated; gaze subscribed=" + gazeSubscribed +
                    "; pointer null=" + (Window.Current.CoreWindow.PointerCursor == null));
            }
            catch (Exception) { /* Activation diagnostics cannot block gaze. */ }
        }

        // Hide only the Windows arrow within this UWP window. The trainer
        // continues drawing its own eye-gaze cursor; the tracker, TD Control
        // companion, and pointer input event handling are unchanged.
        // Local cursor policy ===
        // Hide only this view's Windows arrow while retaining the original cursor for restoration.
        private void HideWindowsPointerCursor()
        {
            try
            {
                var coreWindow = Window.Current.CoreWindow;
                // Windows may reset a CoreWindow cursor as its activation
                // changes. Check actual state instead of trusting a cached
                // boolean that was set on the page's first load.
                if (coreWindow.PointerCursor == null)
                {
                    pointerCursorHidden = true;
                    return;
                }
                if (!pointerCursorHidden)
                    previousPointerCursor = coreWindow.PointerCursor;
                coreWindow.PointerCursor = null;
                pointerCursorHidden = true;
            }
            catch (Exception ex)
            {
                Trace("Unable to hide Windows arrow cursor: " + ex.GetType().Name);
            }
        }

        // Restore the previous view cursor without modifying TD Control or system-wide settings.
        private void RestoreWindowsPointerCursor()
        {
            if (!pointerCursorHidden) return;
            try
            {
                Window.Current.CoreWindow.PointerCursor =
                    previousPointerCursor ?? new CoreCursor(CoreCursorType.Arrow, 0);
                pointerCursorHidden = false;
                previousPointerCursor = null;
            }
            catch (Exception ex)
            {
                Trace("Unable to restore Windows arrow cursor: " + ex.GetType().Name);
            }
        }

        // Startup routing and fallback ===
        // Finish the splash interval and route startup when gaze evidence is available.
        private void OnStartupSplashElapsed(object sender, object e)
        {
            if (startupSplashTimer != null)
            {
                startupSplashTimer.Stop();
                startupSplashTimer.Tick -= OnStartupSplashElapsed;
                startupSplashTimer = null;
            }
            if (startupSplashCompleted || stopping || exitRequested) return;
            startupSplashCompleted = true;
            // Never block splash dismissal on the Windows gaze watcher:
            // EnumerationCompleted is not guaranteed to arrive promptly.
            CompleteStartupAfterTrackerScan();
            if (!startupRouted && !exitRequested && !stopping)
            {
                // Allow briefly for a slower device enumeration before deciding
                // that this is a mouse-only session.
                startupDiscoveryTimer = new DispatcherTimer
                    { Interval = TimeSpan.FromSeconds(StartupDiscoveryTimeoutSeconds) };
                startupDiscoveryTimer.Tick += OnStartupDiscoveryTimeout;
                startupDiscoveryTimer.Start();
            }
        }

        // Stop waiting for startup evidence and select the appropriate input mode.
        private void OnStartupDiscoveryTimeout(object sender, object e)
        {
            StopStartupDiscoveryTimer();
            if (startupRouted || exitRequested || stopping) return;
            Trace((Application.Current as App)?.IsolationMode == null
                ? "Direct gaze startup timed out without valid gaze; selecting mouse mode"
                : "Initial gaze enumeration timed out; selecting startup mode");
            trackerEnumerationFinished = true;
            CompleteStartupAfterTrackerScan();
        }

        // Detach the startup timeout handler and release its timer.
        private void StopStartupDiscoveryTimer()
        {
            if (startupDiscoveryTimer == null) return;
            startupDiscoveryTimer.Stop();
            startupDiscoveryTimer.Tick -= OnStartupDiscoveryTimeout;
            startupDiscoveryTimer = null;
        }

        // Route once after the splash and readiness checks; normal readiness comes from valid gaze samples, not a watcher.
        private void CompleteStartupAfterTrackerScan()
        {
            if (!startupSplashCompleted || startupRouted ||
                exitRequested || stopping) return;
            // A discovered tracker can proceed immediately even when the
            // enumeration-completed notification is delayed or missing.
            if (!trackerSeenDuringEnumeration && !trackerEnumerationFinished) return;
            startupRouted = true;
            StopStartupDiscoveryTimer();
            StartupSplashPanel.Visibility = Visibility.Collapsed;
            if (!trackerSeenDuringEnumeration)
            {
                EnterMouseOnlyFallback();
                return;
            }

            // Keep pointer policy identical in D–G; do not hide the arrow or launch a companion.
            var isolationMode = (Application.Current as App)?.IsolationMode;
            if (isolationMode != "D" && isolationMode != "E" && isolationMode != "F" && isolationMode != "G")
            {
                HideWindowsPointerCursor();
                (Application.Current as App)?.TryStartOverlayCompanion();
            }
            else Trace("ISOLATION " + isolationMode + ": pointer unchanged; companion skipped");
            // Keep the existing single-owner gaze startup and tutorial route.
            if ((Application.Current as App)?.IsolationMode != null)
                ShowScreen(AppScreen.Menu);
            else if (ShouldStartLevelZero())
                StartLevelZero();
            else
                ShowScreen(AppScreen.Menu);
        }

        // Watcher-free normal gaze input ===
        // Acquire the view's gaze source directly and subscribe once; never create a device watcher during ordinary use.
        private void TryStartDirectGaze()
        {
            if (exitRequested || stopping || mouseOnlyFallback || gazeSubscribed ||
                (Application.Current as App)?.IsolationMode != null) return;
            directGazeAttempted = true;
            try
            {
                Trace("DIRECT GAZE: acquiring source; watcher disabled");
                if (gazeSource == null) gazeSource = GazeInputSourcePreview.GetForCurrentView();
                if (gazeSource == null) { Trace("DIRECT GAZE: source unavailable"); return; }
                live = true;
                gazeSource.GazeMoved += OnGazeMoved;
                gazeSubscribed = true;
                Trace("DIRECT GAZE: subscribed; awaiting valid gaze sample");
            }
            catch (Exception ex) { Trace("DIRECT GAZE: setup failed: " + ex); }
        }

        // Diagnostic-only gaze isolation ===
        // Exercise direct source acquisition with optional event delivery but no training actions or companion.
        private void StartDirectGazeIsolation(string mode)
        {
            // No watcher, no tracker enumeration, no cursor or overlay modifications.
            Trace("ISOLATION " + mode + ": BEGIN direct GetForCurrentView; watcher not created");
            try
            {
                gazeSource = GazeInputSourcePreview.GetForCurrentView();
                Trace("ISOLATION " + mode + ": END direct GetForCurrentView; source=" + (gazeSource != null));
                if (gazeSource == null)
                {
                    Trace("ISOLATION INVALID: direct gaze source unavailable");
                    return;
                }
                live = true;
                if (mode == "I")
                {
                    Trace("ISOLATION I: BEGIN GazeMoved subscription");
                    gazeSource.GazeMoved += OnGazeMoved;
                    gazeSubscribed = true;
                    Trace("ISOLATION I: END GazeMoved subscription");
                }
            }
            catch (Exception ex)
            {
                Trace("ISOLATION INVALID: direct gaze setup failed: " + ex);
            }
        }

        // Legacy watcher isolation path ===
        // Route normal requests to direct acquisition; create the legacy watcher only for explicit isolation modes.
        private void OnEnableLive(object sender, RoutedEventArgs e)
        {
            var mode = (Application.Current as App)?.IsolationMode;
            if (mode == null) { TryStartDirectGaze(); return; }
            if (live || stopping || mode == "D" || mode == "H" || mode == "I") return;
            try
            {
                tracePath = Path.Combine(ApplicationData.Current.LocalFolder.Path,
                                         "level1-live-gaze-trace.txt");
                File.WriteAllText(tracePath,
                    "SUPERVISED LIVE GAZE TEST — prior shutdown left TD Control unresponsive.\r\n" +
                    "No gaze coordinate values logged. No automatic exit.\r\n");
            }
            catch (Exception ex)
            {
                LiveStatusText.Visibility = Visibility.Visible;
                LiveStatusText.Text = "Trace unavailable (" +
                                      ex.GetType().Name + ")";
                // File logging is optional; never block review or mouse access.
            }

            live = true;
            LiveStatusText.Text = "Connecting to eye tracker…";
            Trace("BEGIN watcher start");
            try
            {
                watcher = GazeInputSourcePreview.CreateWatcher();
                watcher.Added += OnDeviceAdded;
                watcher.Updated += OnDeviceUpdated;
                watcher.Removed += OnDeviceRemoved;
                watcher.EnumerationCompleted += OnTrackerEnumerationCompleted;
                watcher.Start();
                watcherStarted = true;
                Trace("END watcher start");
            }
            catch (Exception ex)
            {
                Trace("ERROR watcher start: " + ex);
                LiveStatusText.Visibility = Visibility.Visible;
                LiveStatusText.Text = "Tracker setup failed: " + ex.GetType().Name;
                trackerEnumerationFinished = true;
                CompleteStartupAfterTrackerScan();
            }
        }

        // Finish legacy diagnostic discovery on the UI dispatcher.
        private void OnTrackerEnumerationCompleted(GazeDeviceWatcherPreview sender,
                                                    object args)
        {
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (exitRequested || stopping || mouseOnlyFallback) return;
                trackerEnumerationFinished = true;
                CompleteStartupAfterTrackerScan();
            });
        }

        // Mouse fallback ===
        // Release gaze resources where possible, preserve mouse access and display the temporary notice.
        private void EnterMouseOnlyFallback()
        {
            if (mouseOnlyFallback || exitRequested || stopping) return;
            mouseOnlyFallback = true;
            // Direct acquisition can succeed even without a physical tracker.
            // Unsubscribe before releasing the source, including mouse fallback.
            if (directGazeAttempted && gazeSource != null && gazeSubscribed)
            {
                try
                {
                    gazeSource.GazeMoved -= OnGazeMoved;
                    gazeSubscribed = false;
                    Trace("DIRECT GAZE: unsubscribed for mouse fallback");
                }
                catch (Exception ex)
                {
                    Trace("DIRECT GAZE: fallback unsubscribe failed; retain source for exit retry: " + ex);
                }
            }
            live = directGazeAttempted && gazeSubscribed;
            if (!live)
            {
                gazeSubscribed = false;
                gazeSource = null;
            }
            // Stop only the app's watcher. Never alter TD Control.
            if (watcher != null)
            {
                try
                {
                    watcher.Added -= OnDeviceAdded;
                    watcher.Updated -= OnDeviceUpdated;
                    watcher.Removed -= OnDeviceRemoved;
                    watcher.EnumerationCompleted -= OnTrackerEnumerationCompleted;
                    if (watcherStarted) watcher.Stop();
                }
                catch (Exception) { /* Keep mouse control available. */ }
                watcherStarted = false;
                watcher = null;
            }
            RestoreWindowsPointerCursor();
            PreviewDot.Visibility = Visibility.Collapsed;
            LevelZeroEyeCursor.Visibility = Visibility.Collapsed;
            LevelZeroReplayButton.IsEnabled = false;
            LevelZeroReplayButton.Visibility = Visibility.Collapsed;
            ShowScreen(AppScreen.Menu);
            LiveStatusText.Visibility = Visibility.Collapsed;
            NoTrackerNoticePanel.Visibility = Visibility.Visible;
            StopNoTrackerNoticeTimer();
            noTrackerNoticeTimer = new DispatcherTimer
                { Interval = TimeSpan.FromSeconds(10) };
            noTrackerNoticeTimer.Tick += OnNoTrackerNoticeTimeout;
            noTrackerNoticeTimer.Start();
        }

        // Dismiss the fallback notice automatically.
        private void OnNoTrackerNoticeTimeout(object sender, object e)
        {
            DismissNoTrackerNotice();
        }

        // Allow the fallback notice to be dismissed by its button.
        private void OnDismissNoTrackerNotice(object sender, RoutedEventArgs e)
        {
            DismissNoTrackerNotice();
        }

        // Hide the notice and cancel its pending timeout.
        private void DismissNoTrackerNotice()
        {
            StopNoTrackerNoticeTimer();
            NoTrackerNoticePanel.Visibility = Visibility.Collapsed;
        }

        // Detach and release the fallback notice timer.
        private void StopNoTrackerNoticeTimer()
        {
            if (noTrackerNoticeTimer == null) return;
            noTrackerNoticeTimer.Stop();
            noTrackerNoticeTimer.Tick -= OnNoTrackerNoticeTimeout;
            noTrackerNoticeTimer = null;
        }

        // Legacy watcher callbacks — diagnostic modes only ===
        // Handle legacy isolation device discovery on the UI dispatcher.
        private void OnDeviceAdded(GazeDeviceWatcherPreview sender,
                                   GazeDeviceWatcherAddedPreviewEventArgs args)
        {
            if (args.Device != null && args.Device.CanTrackEyes) trackerSeenDuringEnumeration = true;
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (mouseOnlyFallback || stopping || exitRequested) return;
                if (args.Device != null && args.Device.CanTrackEyes)
                    UseReadyDevice(args.Device);
                CompleteStartupAfterTrackerScan();
            });
        }

        // Handle readiness changes for the legacy watcher tests.
        private void OnDeviceUpdated(GazeDeviceWatcherPreview sender,
                                     GazeDeviceWatcherUpdatedPreviewEventArgs args)
        {
            if (args.Device != null && args.Device.CanTrackEyes) trackerSeenDuringEnumeration = true;
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (mouseOnlyFallback || stopping || exitRequested) return;
                if (args.Device != null && args.Device.CanTrackEyes)
                    UseReadyDevice(args.Device);
                CompleteStartupAfterTrackerScan();
            });
        }

        // Release a stale legacy gaze subscription unless recent valid data indicates it is still working.
        private void OnDeviceRemoved(GazeDeviceWatcherPreview sender,
                                     GazeDeviceWatcherRemovedPreviewEventArgs args)
        {
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!live || stopping || exitRequested) return;
                // A Removed event can follow another device's Added/Updated
                // event. If valid cursor samples are still arriving, do not
                // invalidate a functioning gaze subscription.
                if (gazeSubscribed &&
                    (DateTimeOffset.UtcNow - lastValidGazeSampleAt).TotalSeconds < 2)
                {
                    Trace("Gaze device removed, but recent gaze is still valid");
                    return;
                }
                cursorFilter.Reset();
                targetMeasurement.CancelHold();
                HideTargetDwellVisual();
                // Release the stale event subscription without touching
                // the device watcher or shutting down the app. The watcher
                // stays running so a later Ready event can reconnect.
                if (gazeSubscribed && gazeSource != null)
                {
                    try
                    {
                        gazeSource.GazeMoved -= OnGazeMoved;
                        Trace("Gaze event unsubscribed after device removal");
                    }
                    catch (Exception ex)
                    {
                        Trace("Gaze event unsubscribe on removal failed: " + ex);
                    }
                }
                gazeSubscribed = false;
                gazeSource = null;
                LiveStatusText.Visibility = Visibility.Visible;
                LiveStatusText.Text = "Eye tracker disconnected. Waiting for reconnection.";
                Trace("Gaze device removed; awaiting next ready device");
            });
        }

        // Acquire or subscribe to the source for eligible legacy diagnostic modes only.
        private void UseReadyDevice(GazeDevicePreview device)
        {
            if (!live || stopping || exitRequested || mouseOnlyFallback ||
                gazeSubscribed || device == null) return;
            if (!device.CanTrackEyes ||
                device.ConfigurationState != GazeDeviceConfigurationStatePreview.Ready)
            {
                LiveStatusText.Text = "Tracker detected, but gaze not ready";
                return;
            }

            var mode = (Application.Current as App)?.IsolationMode;
            if (mode == "E") return;
            if (mode == "F" && gazeSource != null) return;
            try
            {
                Trace("BEGIN gaze source subscription");
                if (mode == "F" || mode == "G") Trace("ISOLATION " + mode + ": acquiring gaze source");
                var newSource = GazeInputSourcePreview.GetForCurrentView();
                if (newSource == null)
                {
                    LiveStatusText.Visibility = Visibility.Visible;
                    LiveStatusText.Text = "Eye tracker detected. Waiting for gaze input.";
                    Trace("Gaze source unavailable; awaiting device update");
                    return;
                }
                if (mode == "F")
                {
                    gazeSource = newSource;
                    Trace("ISOLATION F: source acquired; no event subscription");
                    return;
                }
                newSource.GazeMoved += OnGazeMoved;
                gazeSource = newSource;
                gazeSubscribed = true;
                if (mode != "G") HideWindowsPointerCursor();
                else Trace("ISOLATION G: subscribed; pointer unchanged");
                Trace("END gaze source subscription");
                LiveStatusText.Visibility = Visibility.Collapsed;
                LiveStatusText.Text = "Eye tracking ready. Look at LEVELS to start.";
            }
            catch (Exception ex)
            {
                Trace("ERROR gaze source subscription: " + ex);
                LiveStatusText.Visibility = Visibility.Visible;
                LiveStatusText.Text = "Unable to start gaze: " + ex.GetType().Name;
            }
        }

        // Gaze sample processing ===
        // Validate raw gaze data, confirm startup readiness, update visual smoothing and drive screen-specific interaction.
        private void OnGazeMoved(GazeInputSourcePreview sender, GazeMovedPreviewEventArgs e)
        {
            if (!live || stopping || exitRequested || mouseOnlyFallback) return;
            // G isolates delivery of gaze events from training/dwell actions.
            var mode = (Application.Current as App)?.IsolationMode;
            if (mode == "G" || mode == "I")
            {
                if (!isolationSampleSeen)
                {
                    isolationSampleSeen = true;
                    Trace("ISOLATION " + mode + ": first gaze event received");
                }
                return;
            }
            Point? screenPoint = e.CurrentPoint?.EyeGazePosition;
            if (!screenPoint.HasValue) return;
            var p = screenPoint.Value;
            if (double.IsNaN(p.X) || double.IsNaN(p.Y) ||
                double.IsInfinity(p.X) || double.IsInfinity(p.Y)) return;
            mostRecentRawGazePosition = p;
            lastValidGazeSampleAt = DateTimeOffset.UtcNow;
            if (mode == null)
            {
                if (!trackerSeenDuringEnumeration)
                {
                    trackerSeenDuringEnumeration = true;
                    Trace("DIRECT GAZE: first valid sample; watcher not created");
                    CompleteStartupAfterTrackerScan();
                }
                if (!startupRouted) return;
                if (directTrackingInterrupted)
                {
                    directTrackingInterrupted = false;
                    Trace("DIRECT GAZE: valid tracking resumed");
                }
            }
            if (LiveStatusText.Visibility == Visibility.Visible &&
                gazeSubscribed)
            {
                LiveStatusText.Visibility = Visibility.Collapsed;
                Trace("Gaze cursor input resumed");
            }

            // UWP gaze points are in application-view coordinates, not
            // coordinates local to the canvas.
            // Show the indicator across the entire page, including Exit.
            // Gaze position remains in UWP view coordinates for button hit tests.
            // All gaze targets, including buttons, share the master stabilized
            // stream and adaptive hitboxes. Exit additionally accepts raw gaze
            // as a safety fallback, so stabilization cannot make it unreachable.
            if (p.X < 0 || p.Y < 0 ||
                p.X > RootLayout.ActualWidth || p.Y > RootLayout.ActualHeight)
            {
                // Eye trackers can report small excursions past the display
                // border. Preserve filter continuity and keep the *visual*
                // cursor at the nearest edge; do not treat those positions as
                // valid training samples or accumulate target dwell.
                double width = RootLayout.ActualWidth;
                double height = RootLayout.ActualHeight;
                if (width > 0 && height > 0)
                {
                    Point edge = new Point(
                        Clamp(p.X, 0, width),
                        Clamp(p.Y, 0, height));
                    UpdateCursor(cursorFilter.Update(edge, DateTimeOffset.UtcNow));
                }
                virtualButtonHold = virtualTargetHold = null;
                cursorFilter.EndHold();
                RecordInterruptedTargetDwell(DateTimeOffset.UtcNow, false);
                HideTargetDwellVisual();
                buttonDwellWheel.Hide();
                if (currentScreen == AppScreen.LevelTwo) InterruptLevelTwoTracking();
                ProcessGazeControl(p, p);
                e.Handled = true;
                return;
            }

            DateTimeOffset sampleTime = DateTimeOffset.UtcNow;
            Point stabilized = cursorFilter.Update(p, sampleTime);
            UpdateCursor(stabilized);
            if (currentScreen == AppScreen.LevelTwo) ProcessLevelTwoSample(stabilized, p, sampleTime);
             if (currentScreen == AppScreen.LevelZero)
                ProcessLevelZeroGaze(p, stabilized);
            if (currentScreen == AppScreen.Lesson)
            {
                Point canvasOrigin = TrainingCanvas.TransformToVisual(this)
                                      .TransformPoint(new Point(0, 0));
                ProcessPosition(new Point(stabilized.X - canvasOrigin.X,
                                          stabilized.Y - canvasOrigin.Y),
                                new Point(p.X - canvasOrigin.X,
                                          p.Y - canvasOrigin.Y));
            }
            ProcessGazeControl(stabilized, p);
            // On training targets the hold is identified separately below.
            // For Home and trivia, only an active untriggered dwell qualifies.
            if (currentScreen != AppScreen.Lesson && currentScreen != AppScreen.LevelTwo)
            {
                bool trainingHold = !gazeControlTriggered &&
                    ((currentScreen == AppScreen.LevelZero && gazeControlTarget == LevelZeroContinueButton) ||
                     (currentScreen == AppScreen.Bonus && IsBonusAnswer(gazeControlTarget)));
                ObserveJitterAssistance(trainingHold ? gazeControlTarget : null, p, stabilized, sampleTime);
            }
            e.Handled = true;
        }


        // All controls use the shared stabilized stream and adaptive hitboxes.
        // Exit additionally accepts a raw-gaze hit to preserve accessibility.
        // Shared dwell and navigation ===
        // Resolve an eligible button, maintain uninterrupted dwell and require deliberate rearming after navigation.
        private void ProcessGazeControl(Point stabilizedPoint, Point rawPoint)
        {
            if (!live || stopping || exitRequested) return;
            var now = DateTimeOffset.UtcNow;
            // Do not allow an event gap to count as uninterrupted dwell.
            if (lastGazeAt != default(DateTimeOffset) &&
                now - lastGazeAt > TimeSpan.FromMilliseconds(500))
            {
                ObserveLevelZeroDwellTarget(false);
                bonusButtonMeasurement.CancelHold();
                gazeControlTarget = null;
                gazeControlTriggered = false;
                buttonDwellWheel.Hide();
            }
            lastGazeAt = now;
            Button target = FindGazeButton(stabilizedPoint, rawPoint);
            if (target == null)
            {
                virtualButtonHold = null;
                ObserveLevelZeroDwellTarget(false);
                bonusButtonMeasurement.CancelHold();
                gazeControlTarget = null;
                gazeControlTriggered = false;
                requireLookAwayAfterNavigation = false;
                buttonDwellWheel.Hide();
                return;
            }
            if (requireLookAwayAfterNavigation)
            {
                double dx = rawPoint.X - lastActivatedGazePosition.X;
                double dy = rawPoint.Y - lastActivatedGazePosition.Y;
                if (dx * dx + dy * dy <
                    NavigationRearmDistance * NavigationRearmDistance)
                {
                    buttonDwellWheel.Hide();
                    return;
                }

                // Start a full, fresh dwell on the new button once the
                // gaze moves deliberately, even if no empty gap was crossed.
                requireLookAwayAfterNavigation = false;
                gazeControlTarget = null;
                gazeControlTriggered = false;
            }
            if (gazeControlTarget != target)
            {
                virtualButtonHold = null;
                ObserveLevelZeroDwellTarget(false);
                if (target == LevelZeroContinueButton &&
                    currentScreen == AppScreen.LevelZero)
                    levelZeroDwellAttempts++;
                gazeControlTarget = target;
                gazeControlEnteredAt = now;
                bonusButtonMeasurement.CancelHold();
                if (IsBonusAnswer(target)) bonusButtonMeasurement.BeginTarget(now);
                gazeControlTriggered = false;
            }
            if (target == LevelZeroContinueButton && !gazeControlTriggered)
                ObserveLevelZeroDwellTarget(true);
            if (gazeControlTriggered) return;
            var buttonCenter = target.TransformToVisual(this).TransformPoint(new Point(target.ActualWidth/2,target.ActualHeight/2));
            ObserveVirtual(ref virtualButtonHold,target,VirtualGazeRecommendations.Kind.Button,buttonCenter,
                Math.Min(target.ActualWidth,target.ActualHeight),false,stabilizedPoint,now,(int)ControlDwell.TotalMilliseconds,true);
            if (IsBonusAnswer(target)) bonusButtonMeasurement.Observe(rawPoint, now, true);
            double progress = (now - gazeControlEnteredAt).TotalMilliseconds /
                              ControlDwell.TotalMilliseconds;
            buttonDwellWheel.Present(target, progress);
            if (progress < 1.0) return;
            virtualGaze.Finish(ref virtualButtonHold,now,VirtualEligible);
            gazeControlTriggered = true;
            selectionSound.Play();
            if (target == LevelZeroContinueButton)
                FinishLevelZeroDiagnosticDwell();
            lastActivatedGazePosition = rawPoint;
            buttonDwellWheel.Hide();
            // New screen buttons re-arm after intentional eye movement.
            if (target == ExitButton)
                OnExitRequested(null, null);
            else if (target == LevelsMenuButton)
                OnOpenLevels(null, null);
            else if (target == TdControlMenuButton)
                OnTdControlTrainer(null, null);
            else if (target == DiagnosticsMenuButton)
                OnOpenDiagnostics(null, null);
            else if (target == DiagnosticsBackButton)
                OnBackToMenu(null, null);
            else if (target == DiagnosticsOverviewTabButton ||
                     target == DiagnosticsSkillsTabButton ||
                     target == DiagnosticsMapsTabButton ||
                     target == DiagnosticsSessionsTabButton)
                SelectDiagnosticsTab(target);
            else if (target == TherapistExportButton)
                OnExportTherapistReport(null, null);
            else if (target == LevelZeroContinueButton)
                OnLevelZeroContinue(null, null);
            else if (target == LevelZeroBackButton)
                OnLevelZeroBack(null, null);
            else if (target == directionalDetailsButton)
                OnDirectionalDetailsClicked(null, null);
            else if (target == SkillsIntroButton || target == SkillsTargetsButton ||
                     target == SkillsDwellButton ||
                     target == SkillsTrackingButton || target == SkillsEnduranceButton ||
                     target == SkillsFunctionButton)
                SelectSkillsCategory(Array.IndexOf(skillCategoryButtons, target));
            else if (target == SettingsMenuButton)
                OnDisplaySettingsRequested(null, null);
            else if (target == LevelsBackButton)
                OnBackToMenu(null, null);
            else if (target == LessonBackButton || target == BonusBackButton || target == levelTwoBack)
                OnBackToLevels(null, null);
            else if (target == BonusTrueButton || target == BonusFalseButton)
                SubmitBonusAnswer(target == BonusTrueButton, true);
            else if (target == LevelZeroReplayButton)
                OnLevelZeroReplay(null, null);
            else if (target == LevelOneButton)
                OnLevelOne(null, null);
            else if (target == LevelTwoButton || target == LevelThreeButton ||
                     target == LevelFourButton || target == LevelFiveButton ||
                     target == LevelSixButton)
                OnPlaceholderLevel(target, null);
            else if (target == ShorterButton)
                OnReferenceShorter(null, null);
            else if (target == LongerButton)
                OnReferenceLonger(null, null);
            else if (target == ResetDpiButton)
                OnResetWindowsDpi(null, null);
            else if (target == SettingsExitButton)
                OnCancelDisplay(null, null);
        }

        // Central registration point for every gaze button on this page.
        // Future buttons are added to this collection, not given bespoke
        // filters, geometry, or dwell timers.
        // Return the controls eligible for gaze selection on the current screen.
        private Button[] GetGazeButtons()
        {
            // Reuse registered arrays; no allocations on gaze-move events.
            switch (currentScreen)
            {
                case AppScreen.Levels: return levelsButtons;
                case AppScreen.LevelTwo: return levelTwoBackButtons;
                case AppScreen.Lesson: return lessonButtons;
                case AppScreen.Bonus:
                    return bonusIntroActive ? bonusBackOnlyButtons :
                           triviaAwaitingAnswer ? bonusButtons : bonusBackOnlyButtons;
                case AppScreen.Settings: return displayButtons;
                case AppScreen.LevelZero:
                    return levelZeroStage == LevelZeroStage.Continue
                        ? levelZeroContinueButtons : levelZeroBackButtons;
                case AppScreen.Diagnostics:
                    return selectedDiagnosticsTab == DiagnosticsTab.Skills
                        ? diagnosticsSkillsButtons :
                        selectedDiagnosticsTab == DiagnosticsTab.Sessions
                            ? diagnosticsSessionsButtons : diagnosticsButtons;
                default: return menuButtons;
            }
        }

        // Invalidate cached interaction bounds when layout geometry changes.
        private void OnGazeLayoutSizeChanged(object sender, SizeChangedEventArgs e)
        {
            gazeButtonBounds.Clear();
            lastDrawnGazeCursor = new Point(double.NaN, double.NaN);
        }

        // Find the eligible control using the shared adaptive hit testing policy.
        private Button FindGazeButton(Point stabilizedPoint, Point rawPoint)
        {
            foreach (Button button in GetGazeButtons())
            {
                if (InsideButton(button, stabilizedPoint))
                    return button;

                // For the safety-critical Exit button, accept the same
                // adaptive hit region under raw gaze as well. This prevents
                // smoothing from delaying access when attention shifts to Exit.
                if ((button == ExitButton || button == levelTwoBack || button == LessonBackButton || button == BonusBackButton || button == LevelZeroBackButton) &&
                    InsideButton(button, rawPoint))
                    return button;
            }
            return null;
        }

        // Test the gaze coordinate against a button's current interaction geometry.
        private bool InsideButton(Button button, Point gaze)
        {
            if (button == null || !button.IsEnabled ||
                button.Visibility != Visibility.Visible ||
                button.ActualWidth <= 0 || button.ActualHeight <= 0) return false;

            Rect bounds;
            if (button == levelTwoBack || button == LessonBackButton || button == LevelZeroBackButton || !gazeButtonBounds.TryGetValue(button, out bounds) ||
                bounds.Width != button.ActualWidth ||
                bounds.Height != button.ActualHeight)
            {
                // Only calculate transforms when the visual layout changes,
                // never on every incoming eye-gaze sample.
                Point origin = button.TransformToVisual(this)
                                     .TransformPoint(new Point(0, 0));
                bounds = new Rect(origin.X, origin.Y,
                                  button.ActualWidth, button.ActualHeight);
                gazeButtonBounds[button] = bounds;
            }
            return AdaptiveHitTesting.ContainsRectangle(
                gaze, bounds, gazeProfile.HitBoxScale);
        }

        // Switch the visible training screen and reset navigation and dwell state.
        private InstructionAnimation lessonExample, zeroExample, twoExample;
        private void StopInstructionExamples()
        {
            lessonExample?.Stop(); zeroExample?.Stop(); twoExample?.Stop();
        }
        private void ShowScreen(AppScreen screen)
        {
            StopInstructionExamples();
            ClearInstructionSkip();
            practiceStartSound.Stop();
            completionSound.Stop();
            shuffleImpactSound.Stop();
            RegisterButtonSounds(RootLayout);
            virtualButtonHold = virtualTargetHold = null;
            virtualGaze.Flush();
            gazeButtonBounds.Clear();
            lastDrawnGazeCursor = new Point(double.NaN, double.NaN);
            if (screen != AppScreen.Diagnostics)
                HideTherapistExportConfirmation();
            if (currentScreen == AppScreen.LevelTwo && screen != AppScreen.LevelTwo) StopLevelTwo();
            if (currentScreen == AppScreen.LevelZero && screen != AppScreen.LevelZero)
                StopLevelZero();
            if (currentScreen != screen && (currentScreen == AppScreen.Lesson || currentScreen == AppScreen.Bonus))
                StopLessonNarration();
            // Navigating away from the celebration must not fire a stale transition.
            if (screen != AppScreen.Lesson)
            {
                CancelTargetDelay();
                CancelBonusTransition();
            }
            if (screen != AppScreen.Bonus) CancelBonusQuestionTimer();
            HideSessionProgress();
            lessonIntroActive = screen == AppScreen.Lesson && lessonIntroActive;
            bonusIntroActive = screen == AppScreen.Bonus && bonusIntroActive;
            if (screen != AppScreen.Lesson) LessonIntroOverlay.Visibility = Visibility.Collapsed;
            if (screen != AppScreen.Bonus) BonusIntroOverlay.Visibility = Visibility.Collapsed;
            AppScreen previousScreen = currentScreen;
            currentScreen = screen;
            // Any live-gaze screen transition (including automatic lesson
            // completion) needs a deliberate movement before another
            // button can activate. Startup and mouse-only use do not.
            requireLookAwayAfterNavigation = live && previousScreen != screen;
            if (requireLookAwayAfterNavigation)
                lastActivatedGazePosition = mostRecentRawGazePosition;
            gazeControlTarget = null;
            gazeControlTriggered = false;
            bonusButtonMeasurement.CancelHold();
            lastGazeAt = default(DateTimeOffset);
            // Old-screen smoothing must not slow acquisition on this screen.
            // Gaze device lifetime and controlled Exit are untouched.
            cursorFilter.Reset();
            displaySettingsVisible = screen == AppScreen.Settings;
            if (displaySettingsVisible) StartExampleBarAnimation();
            else StopExampleBarAnimation();
            LevelZeroPanel.Visibility = screen == AppScreen.LevelZero
                ? Visibility.Visible : Visibility.Collapsed;
            LevelZeroEyeCursor.Visibility = screen == AppScreen.LevelZero
                ? Visibility.Visible : Visibility.Collapsed;
            PreviewDot.Visibility = screen == AppScreen.LevelZero
                ? Visibility.Collapsed : PreviewDot.Visibility;
            if (levelTwoPanel != null) levelTwoPanel.Visibility = screen == AppScreen.LevelTwo ? Visibility.Visible : Visibility.Collapsed;
            HomePanel.Visibility = screen == AppScreen.Menu ? Visibility.Visible : Visibility.Collapsed;
            LevelsPanel.Visibility = screen == AppScreen.Levels ? Visibility.Visible : Visibility.Collapsed;
            LessonPanel.Visibility = screen == AppScreen.Lesson ? Visibility.Visible : Visibility.Collapsed;
            BonusPanel.Visibility = screen == AppScreen.Bonus ? Visibility.Visible : Visibility.Collapsed;
            DisplaySettingsPanel.Visibility = screen == AppScreen.Settings ? Visibility.Visible : Visibility.Collapsed;
            DiagnosticsPanel.Visibility = screen == AppScreen.Diagnostics ? Visibility.Visible : Visibility.Collapsed;
            if (screen == AppScreen.Diagnostics)
            {
                RefreshDiagnosticGrids();
                RefreshTrainingReport();
                SelectDiagnosticsTab(DiagnosticsOverviewTabButton);
            }
            targetMeasurement.CancelHold();
            buttonDwellWheel.Hide();
            HideTargetDwellVisual();
            TargetRing.Visibility = Visibility.Collapsed;
            TargetBullseye.Visibility = Visibility.Collapsed;
            // Keep triggered gaze locked until the next look-away event.
            // This prevents entering another screen while still gazing at
            // the same coordinates from the previous screen's button.
            if (screen != AppScreen.Lesson) UpdateAccuracyDisplay();
        }

        // Count only active gaze-guided practice, excluding menu time,
        // unavailable gaze tracking, long suspension gaps, and shutdown.
        // Practice time and tracking recovery ===
        // Check gaze readiness and gaps, reset interrupted holds, and accumulate eligible practice time.
        private void OnPracticeTimerTick(object sender, object e)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            double elapsed = (now - lastPracticeTick).TotalSeconds;
            lastPracticeTick = now;
            if (!exitRequested && !stopping && !mouseOnlyFallback &&
                (Application.Current as App)?.IsolationMode == null)
            {
                if (!startupRouted && !gazeSubscribed) TryStartDirectGaze();
                if (startupRouted && gazeSubscribed && trackerSeenDuringEnumeration &&
                    !directTrackingInterrupted && (now - lastValidGazeSampleAt).TotalSeconds > 2)
                {
                    directTrackingInterrupted = true;
                    if (currentScreen == AppScreen.Lesson && targetCell >= 0) targetTrialInterrupted = true;
                    cursorFilter.Reset();
                    targetMeasurement.CancelHold();
                    bonusButtonMeasurement.CancelHold();
                    ObserveLevelZeroDwellTarget(false);
                    gazeControlTarget = null;
                    gazeControlTriggered = false;
                    HideTargetDwellVisual();
                    buttonDwellWheel.Hide();
                    LiveStatusText.Text = "Waiting for gaze input…";
                    LiveStatusText.Visibility = Visibility.Visible;
                    Trace("DIRECT GAZE: tracking gap; existing subscription retained for recovery");
                }
            }
            if (exitRequested || stopping || mouseOnlyFallback || !live ||
                (currentScreen != AppScreen.Lesson && currentScreen != AppScreen.Bonus && currentScreen != AppScreen.LevelTwo) ||
                lastValidGazeSampleAt == default(DateTimeOffset) ||
                (now - lastValidGazeSampleAt).TotalSeconds > 2) return;
            trainingReport.AddPracticeSeconds(elapsed);
        }

        // Display a directional performance trend with the corresponding visual treatment.
        private static void SetTrend(TextBlock label, int trend)
        {
            // Up means improved; for jitter an improvement is a reduction.
            label.Text = trend > 0 ? "▲" : trend < 0 ? "▼" : "—";
            label.Foreground = trend > 0 ? GoodBrush :
                               trend < 0 ? PoorBrush : WhiteTextBrush;
        }

        // Arrows indicate actual filter percentage rising or falling.
        // A decrease in filtering is not by itself proof of better precision.
        // Display the direction of assistance changes separately from performance scores.
        private static void SetSmoothingTrend(TextBlock label, int direction)
        {
            label.Text = direction > 0 ? "▲" : direction < 0 ? "▼" : "—";
            label.Foreground = WhiteTextBrush;
        }

        // Report the actual jitter-controlled assistance, never overwrite it
        // with the accuracy-based profile. Hitbox adaptation is unchanged.
        private void ApplyAdaptiveSmoothingAndRecord()
        {
            trainingReport.RecordSmoothing(cursorFilter.SmoothingLevel);
        }

        // Calibrate only during an intentional stationary hold. Filtered data
        // is used solely by the assistance controller, not skill diagnostics.
        private void ObserveJitterAssistance(object hold, Point raw, Point filtered, DateTimeOffset now)
        {
            if (displayScale == null || mouseOnlyFallback || !live ||
                (Application.Current as App)?.IsolationMode != null) return;
            if (cursorFilter.ObserveHold(hold, raw, filtered, now, displayScale.ViewUnitsPerMillimeter))
                ApplyAdaptiveSmoothingAndRecord();
        }

        // Diagnostics reporting ===
        // Update the diagnostics overview from persisted training aggregates.
        private void RefreshTrainingReport()
        {
            int finished = 0;
            for (int level = 1; level <= 6; level++)
                if (trainingProgress.IsCompleted(level)) finished++;
            ReportLevelsText.Text = finished + " / 6";
            ReportRunsText.Text = trainingReport.CompletedRuns.ToString();
            ReportHoursText.Text = trainingReport.PracticeHours.ToString("0.00") + " h";
            var suggestion = virtualGaze.Calculate();
            RecommendedDwellText.Text = suggestion.DwellText;
            RecommendedSizeText.Text = suggestion.SizeText;
            RenderMinimumButtonSizeGraphic(suggestion);
            // Overall is the existing persistent adaptive accuracy score.
            ReportOverallText.Text = gazeProfile.Acquisitions > 0
                ? gazeProfile.AccuracyScore.ToString("0") + "%" : "NA";
            ReportAccuracyText.Text = trainingReport.LatestAccuracy.HasValue
                ? trainingReport.LatestAccuracy.Value.ToString("0") + "%" : "NA";
            ReportJitterText.Text = trainingReport.LatestJitter.HasValue
                ? trainingReport.LatestJitter.Value.ToString("0.0") + " mm" : "NA";
            SetTrend(ReportOverallTrend, trainingReport.OverallTrend);
            SetTrend(ReportAccuracyTrend, trainingReport.AccuracyTrend);
            SetTrend(ReportJitterTrend, trainingReport.JitterTrend);
            ReportSmoothingText.Text = cursorFilter.SmoothingLevel.ToString() + "%";
            SetSmoothingTrend(ReportSmoothingTrend, trainingReport.SmoothingTrend);
        }

        // Static, common millimeter scale. Never fabricate missing gaze samples.
        private void RenderMinimumButtonSizeGraphic(VirtualGazeRecommendations.Result suggestion)
        {
            var points = virtualGaze.PlotOffsets;
            MinimumButtonSizeGraphic.Children.Clear();
            lastSizeSuggestion = suggestion;
            double width = MinimumButtonSizeGraphic.ActualWidth;
            double height = MinimumButtonSizeGraphic.ActualHeight;
            double centerX = width / 2;
            double centerY = height / 2;
            // Use physical scale without a Viewbox or fit-to-panel transformation.
            double scale = displayScale?.ViewUnitsPerMillimeter ?? 96.0 / 25.4;
            MinimumButtonSizeGraphic.Clip = new Windows.UI.Xaml.Media.RectangleGeometry
            {
                Rect = new Rect(0, 0, width, height)
            };
            var cyan = new SolidColorBrush(Color.FromArgb(255,105,230,255));
            foreach (Point p in points)
            {
                var dot = new Windows.UI.Xaml.Shapes.Ellipse { Width=4, Height=4, Fill=cyan, Opacity=.8, IsHitTestVisible=false };
                Canvas.SetLeft(dot,centerX+p.X*scale-2);
                Canvas.SetTop(dot,centerY+p.Y*scale-2);
                MinimumButtonSizeGraphic.Children.Add(dot);
            }
            // Compare recent settled dispersion with the historical virtual
            // control recommendation at the same physical scale. Never
            // imply that a small recent cluster proves safe selection.
            if (suggestion.PlotN >= 30 && suggestion.PlotDiameter95 > 0 &&
                (suggestion.DisplaySize <= 0 || Math.Abs(suggestion.DisplaySize-suggestion.PlotDiameter95) >= 1))
            {
                double clusterDiameter = suggestion.PlotDiameter95 * scale;
                var cluster = new Windows.UI.Xaml.Shapes.Ellipse { Width=clusterDiameter, Height=clusterDiameter,
                    Stroke=cyan, StrokeThickness=1.5, StrokeDashArray=new DoubleCollection { 2, 2 }, IsHitTestVisible=false };
                Canvas.SetLeft(cluster,centerX-clusterDiameter/2);
                Canvas.SetTop(cluster,centerY-clusterDiameter/2);
                MinimumButtonSizeGraphic.Children.Add(cluster);
            }
            if (suggestion.DisplaySize > 0)
            {
                double diameter = suggestion.DisplaySize * scale;
                var boundary = new Windows.UI.Xaml.Shapes.Ellipse { Width=diameter, Height=diameter,
                    Stroke=new SolidColorBrush(Colors.Gold), StrokeThickness=3, IsHitTestVisible=false };
                if (!suggestion.HasPair)
                    boundary.StrokeDashArray = new DoubleCollection { 4, 3 };
                Canvas.SetLeft(boundary,centerX-diameter/2);
                Canvas.SetTop(boundary,centerY-diameter/2);
                MinimumButtonSizeGraphic.Children.Add(boundary);
            }
            var origin = new Windows.UI.Xaml.Shapes.Ellipse { Width=7, Height=7,
                Fill=new SolidColorBrush(Colors.White), IsHitTestVisible=false };
            Canvas.SetLeft(origin,centerX-3.5);
            Canvas.SetTop(origin,centerY-3.5);
            MinimumButtonSizeGraphic.Children.Add(origin);
            // Keep the Overview concise; detailed evidence remains in the export.
            MinimumButtonCaption.Text = suggestion.DisplaySize > 0
                ? "Cyan: measured gaze · Gold: suggested button size" +
                    (suggestion.HasPair ? "" : " (provisional)")
                : "More practice needed to estimate button size.";
            if (suggestion.DisplaySize > 0 && suggestion.DisplaySize * scale > Math.Min(width,height))
                MinimumButtonCaption.Text += " · Actual-size circle clipped.";

        }

        // Both maps use the same screen coordinates and 7x5 region geometry.
        // The colors are provisional performance bands, not medical cutoffs.
        private static readonly SolidColorBrush NoDataBrush =
            new SolidColorBrush(Color.FromArgb(255, 38, 53, 75));
        private static readonly SolidColorBrush GoodBrush =
            new SolidColorBrush(Color.FromArgb(255, 22, 101, 52));
        private static readonly SolidColorBrush MediumBrush =
            new SolidColorBrush(Color.FromArgb(255, 133, 77, 14));
        private static readonly SolidColorBrush PoorBrush =
            new SolidColorBrush(Color.FromArgb(255, 153, 27, 27));
        private static readonly SolidColorBrush WhiteTextBrush =
            new SolidColorBrush(Colors.White);

        // Create the reusable regional accuracy and jitter cell controls.
        private void BuildDiagnosticGrids()
        {
            CreateDiagnosticGrid(AccuracyHeatmapGrid, accuracyCells, accuracyCellBorders);
            CreateDiagnosticGrid(JitterHeatmapGrid, jitterCells, jitterCellBorders);
            RefreshDiagnosticGrids();
        }

        // Populate the supplied diagnostic grid and retain references to its labels and borders.
        private static void CreateDiagnosticGrid(Grid container, TextBlock[,] labels,
                                                 Border[,] backgrounds)
        {
            for (int row = 0; row < SpatialAccuracyMap.Rows; row++)
                container.RowDefinitions.Add(new RowDefinition
                { Height = new GridLength(1, GridUnitType.Star) });
            for (int col = 0; col < SpatialAccuracyMap.Columns; col++)
                container.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });

            for (int row = 0; row < SpatialAccuracyMap.Rows; row++)
                for (int col = 0; col < SpatialAccuracyMap.Columns; col++)
                {
                    var cell = new Border
                    {
                        Margin = new Thickness(2),
                        BorderBrush = new SolidColorBrush(
                            Color.FromArgb(255, 52, 82, 117)),
                        BorderThickness = new Thickness(1),
                        Background = NoDataBrush,
                        CornerRadius = new CornerRadius(2)
                    };
                    var text = new TextBlock
                    {
                        Text = "NA",
                        FontSize = 18,
                        FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                        Foreground = WhiteTextBrush,
                        TextAlignment = TextAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    cell.Child = text;
                    Grid.SetRow(cell, row);
                    Grid.SetColumn(cell, col);
                    container.Children.Add(cell);
                    labels[row, col] = text;
                    backgrounds[row, col] = cell;
                }
        }

        // Refresh regional cell values and visual treatment without rebuilding the grids.
        private void RefreshDiagnosticGrids()
        {
            for (int row = 0; row < SpatialAccuracyMap.Rows; row++)
                for (int col = 0; col < SpatialAccuracyMap.Columns; col++)
                {
                    double? accuracy = spatialAccuracy.Score(row, col);
                    accuracyCells[row, col].Text = accuracy.HasValue
                        ? Math.Round(accuracy.Value).ToString() + "%" : "NA";
                    accuracyCellBorders[row, col].Background = !accuracy.HasValue
                        ? NoDataBrush : accuracy.Value >= 80 ? GoodBrush :
                          accuracy.Value >= 60 ? MediumBrush : PoorBrush;

                    double? jitter = spatialJitter.AverageMillimeters(row, col);
                    jitterCells[row, col].Text = jitter.HasValue
                        ? jitter.Value.ToString("0.0") : "NA";
                    jitterCellBorders[row, col].Background = !jitter.HasValue
                        ? NoDataBrush : jitter.Value <= 2 ? GoodBrush :
                          jitter.Value <= 4 ? MediumBrush : PoorBrush;
                }
        }

        // Store only the physical RMS dispersion of a completed settled hold.
        // Conversion uses the existing DPI/reference-bar screen size setting.
        // Convert measured spread to millimeters and record the corresponding regional measurement.
        private void RecordMeasuredJitter(Point screenCenter, TargetPerformance result)
        {
            if (!live || result == null || !result.JitterViewUnits.HasValue ||
                displayScale == null || displayScale.ViewUnitsPerMillimeter <= 0) return;
            double jitterMillimeters = displayScale.ToMillimeters(result.JitterViewUnits.Value);
            spatialJitter.Record(screenCenter, RootLayout.ActualWidth,
                                 RootLayout.ActualHeight, jitterMillimeters);
            trainingReport.RecordJitter(jitterMillimeters);
        }

        // Navigation and lesson controls ===
        // Navigate to the lesson selection screen.
        private void OnOpenLevels(object sender, RoutedEventArgs e)
        {
            if (stopping || exitRequested) return;
            UpdateLevelBadges();
            LevelsNoticeText.Text = "";
            ShowScreen(AppScreen.Levels);
        }

        // Handle the TD Control trainer menu action.
        private void OnTdControlTrainer(object sender, RoutedEventArgs e)
        {
            if (stopping || exitRequested || currentScreen != AppScreen.Menu) return;
            HomeNoticeText.Text = "TD Control Trainer is coming soon.";
        }

        // Skills diagnostics ===
        // Initialize the skills diagnostics display, retaining unavailable measurements as NA.
        private void BuildSkillsGrid()
        {
            for (int i = 0; i < 3; i++)
                SkillsMetricsGrid.RowDefinitions.Add(new RowDefinition
                { Height = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 2; i++)
                SkillsMetricsGrid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });

            for (int i = 0; i < 6; i++)
            {
                var card = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(255, 33, 78, 131)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(255, 118, 185, 243)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(15),
                    IsHitTestVisible = i == 4
                };
                var content = new StackPanel
                {
                    Spacing = 7,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var heading = new TextBlock
                {
                    Foreground = WhiteTextBrush,
                    FontSize = 21,
                    FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                var value = new TextBlock
                {
                    Text = "NA",
                    Foreground = WhiteTextBrush,
                    FontSize = 30,
                    FontWeight = Windows.UI.Text.FontWeights.Bold,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                var detail = new TextBlock
                {
                    Foreground = new SolidColorBrush(
                        Color.FromArgb(255, 222, 233, 248)),
                    FontSize = 16,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                var status = new TextBlock
                {
                    Text = "NOT YET RECORDED",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(
                        Color.FromArgb(255, 174, 200, 230)),
                    FontSize = 13,
                    FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center
                };
                content.Children.Add(heading);
                content.Children.Add(value);
                content.Children.Add(detail);
                content.Children.Add(status);
                if (i == 4) BuildDirectionalCard(card, content);
                else card.Child = content;
                Grid.SetRow(card, i / 2);
                Grid.SetColumn(card, i % 2);
                SkillsMetricsGrid.Children.Add(card);
                skillMetricNames[i] = heading;
                skillMetricValues[i] = value;
                skillMetricStatuses[i] = status;
                skillMetricDetails[i] = detail;
            }
        }

        // Directional diagnostic details ===
        // Keep the toggle in one fixed corner of the card so looking at it
        // cannot immediately select a newly positioned control.
        private void BuildDirectionalCard(Border card, StackPanel summary)
        {
            directionalSummaryPanel = summary;
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.Children.Add(summary);
            directionalCanvas = new Canvas { Width = 420, Height = 184, IsHitTestVisible = false };
            directionalGraphic = new Viewbox
            {
                Child = directionalCanvas, Stretch = Stretch.Uniform,
                Visibility = Visibility.Collapsed, IsHitTestVisible = false
            };
            layout.Children.Add(directionalGraphic);
            directionalDetailsButton = new Button
            {
                Content = "DETAILS",
                Style = (Style)Resources["SecondaryGazeButton"],
                MinWidth = 104, MinHeight = 64,
                Padding = new Thickness(8),
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            directionalDetailsButton.Click += OnDirectionalDetailsClicked;
            Grid.SetColumn(directionalDetailsButton, 1);
            layout.Children.Add(directionalDetailsButton);
            card.Child = layout;
        }

        // Shared click and gaze-dwell action. Do not clear gazeControlTriggered:
        // the learner must look away before activating the same toggle again.
        private void OnDirectionalDetailsClicked(object sender, RoutedEventArgs e)
        {
            if (stopping || exitRequested || currentScreen != AppScreen.Diagnostics ||
                selectedDiagnosticsTab != DiagnosticsTab.Skills || selectedSkillCategory != 0) return;
            SetDirectionalDetails(!directionalDetailsVisible);
            gazeButtonBounds.Clear();
        }

        private void SetDirectionalDetails(bool visible)
        {
            directionalDetailsVisible = visible;
            directionalSummaryPanel.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
            directionalGraphic.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            directionalDetailsButton.Content = visible ? "SUMMARY" : "DETAILS";
            if (visible) DrawDirectionalCompass();
        }

        // Draw eight measured first-hold success rates around the overall
        // directional score. NA and trial counts distinguish missing data
        // from actual zero-percent performance. Colors are descriptive only.
        private void DrawDirectionalCompass()
        {
            directionalCanvas.Children.Clear();
            const double cx = 210, cy = 92;
            var white = WhiteTextBrush;
            string[] names = { "Right", "Down-right", "Down", "Down-left",
                "Left", "Up-left", "Up", "Up-right" };
            for (int i = 0; i < 8; i++)
            {
                int successes, trials;
                levelOneDiagnostics.GetDirectionCounts(i, out successes, out trials);
                double rate = trials == 0 ? 0 : 100.0 * successes / trials;
                Brush brush = trials == 0 ? NoDataBrush :
                    rate >= 90 ? GoodBrush : rate >= 70 ? MediumBrush : PoorBrush;
                double angle = i * Math.PI / 4;
                double dx = Math.Cos(angle), dy = Math.Sin(angle);
                // Elliptical arrangement fits the existing wide diagnostic card.
                double ex = cx + dx * 82, ey = cy + dy * 40;
                var line = new Windows.UI.Xaml.Shapes.Line
                {
                    X1 = cx + dx * 31, Y1 = cy + dy * 29,
                    X2 = ex, Y2 = ey,
                    Stroke = brush, StrokeThickness = 5,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                directionalCanvas.Children.Add(line);
                var arrow = new Windows.UI.Xaml.Shapes.Polygon
                {
                    Fill = brush,
                    Points = new PointCollection
                    {
                        new Point(ex + dx * 5, ey + dy * 5),
                        new Point(ex - dx * 8 - dy * 6, ey - dy * 8 + dx * 6),
                        new Point(ex - dx * 8 + dy * 6, ey - dy * 8 - dx * 6)
                    }
                };
                directionalCanvas.Children.Add(arrow);
                string score = trials == 0 ? "NA" :
                    Math.Round(rate).ToString() + "% (" + successes + "/" + trials + ")";
                var label = new TextBlock
                {
                    Width = 116, Height = 38,
                    Text = names[i] + "\n" + score,
                    Foreground = white, FontSize = 14,
                    FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center
                };
                Canvas.SetLeft(label, cx + dx * 145 - 58);
                Canvas.SetTop(label, cy + dy * 72 - 19);
                directionalCanvas.Children.Add(label);
            }
            var center = new Border
            {
                Width = 60, Height = 54, CornerRadius = new CornerRadius(27),
                BorderThickness = new Thickness(2), BorderBrush = white,
                Background = new SolidColorBrush(Color.FromArgb(255, 33, 78, 131)),
                Child = new TextBlock
                {
                    Text = levelOneDiagnostics.Latest(4), Foreground = white,
                    FontSize = 18, FontWeight = Windows.UI.Text.FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            Canvas.SetLeft(center, cx - 30);
            Canvas.SetTop(center, cy - 27);
            directionalCanvas.Children.Add(center);
        }

        // Select the requested skills diagnostic category.
        private void OnSkillsCategoryClicked(object sender, RoutedEventArgs e)
        {
            if (currentScreen != AppScreen.Diagnostics ||
                selectedDiagnosticsTab != DiagnosticsTab.Skills ||
                stopping || exitRequested) return;
            SelectSkillsCategory(Array.IndexOf(skillCategoryButtons, sender as Button));
        }

        // Populate the six metric slots for the selected category.
        private void SelectSkillsCategory(int category)
        {
            if (category < 0 || category >= SkillMetrics.Length) return;
            selectedSkillCategory = category;
            SetDirectionalDetails(false);
            directionalDetailsButton.Visibility = category == 0 ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < 6; i++)
            {
                string[] parts = SkillMetrics[category][i].Split('|');
                skillMetricNames[i].Text = parts[0];
                skillMetricDetails[i].Text = parts[1];
                // Future-level measures remain NA until collected.
                skillMetricValues[i].Text = "NA";
                skillMetricValues[i].FontSize = 30;
                skillMetricStatuses[i].Text = "NOT YET RECORDED";
                if (category == 1)
                {
                    skillMetricValues[i].Text = levelTwoStats.Latest(i);
                    skillMetricStatuses[i].Text = levelTwoStats.Summary(i);
                }
                if (category == 0)
                {
                    skillMetricValues[i].Text = levelOneDiagnostics.Latest(i);
                    skillMetricStatuses[i].Text = levelOneDiagnostics.Summary(i);
                    if (dwellTargetSkills.Latest(i) != "NA")
                        skillMetricDetails[i].Text += "\nLevel 2 (2000 ms): " + dwellTargetSkills.Latest(i);
                    // Individual direction counts appear in the optional compass view.
                }
            }
            for (int i = 0; i < skillCategoryButtons.Length; i++)
                skillCategoryButtons[i].Style = (Style)Resources[
                    i == category ? "PrimaryGazeButton" : "SecondaryGazeButton"];
        }

        // Route a diagnostics tab selection.
        private void OnDiagnosticsTabClicked(object sender, RoutedEventArgs e)
        {
            if (currentScreen != AppScreen.Diagnostics || stopping || exitRequested)
                return;
            SelectDiagnosticsTab(sender as Button);
        }

        // Update the active diagnostic section and its selection state.
        private void SelectDiagnosticsTab(Button selected)
        {
            gazeButtonBounds.Clear();
            if (selected == DiagnosticsOverviewTabButton)
                selectedDiagnosticsTab = DiagnosticsTab.Overview;
            else if (selected == DiagnosticsSkillsTabButton)
                selectedDiagnosticsTab = DiagnosticsTab.Skills;
            else if (selected == DiagnosticsMapsTabButton)
                selectedDiagnosticsTab = DiagnosticsTab.Maps;
            else if (selected == DiagnosticsSessionsTabButton)
                selectedDiagnosticsTab = DiagnosticsTab.Sessions;
            else return;

            DiagnosticsOverviewPanel.Visibility =
                selectedDiagnosticsTab == DiagnosticsTab.Overview
                    ? Visibility.Visible : Visibility.Collapsed;
            DiagnosticsSkillsPanel.Visibility =
                selectedDiagnosticsTab == DiagnosticsTab.Skills
                    ? Visibility.Visible : Visibility.Collapsed;
            DiagnosticsMapsPanel.Visibility =
                selectedDiagnosticsTab == DiagnosticsTab.Maps
                    ? Visibility.Visible : Visibility.Collapsed;
            DiagnosticsSessionsPanel.Visibility =
                selectedDiagnosticsTab == DiagnosticsTab.Sessions
                    ? Visibility.Visible : Visibility.Collapsed;
            if (selectedDiagnosticsTab == DiagnosticsTab.Skills)
                SelectSkillsCategory(selectedSkillCategory);
            if (selectedDiagnosticsTab == DiagnosticsTab.Sessions)
                RefreshLevelZeroSessionHistory();

            DiagnosticsOverviewTabButton.Style = (Style)Resources[
                selectedDiagnosticsTab == DiagnosticsTab.Overview
                    ? "PrimaryGazeButton" : "SecondaryGazeButton"];
            DiagnosticsSkillsTabButton.Style = (Style)Resources[
                selectedDiagnosticsTab == DiagnosticsTab.Skills
                    ? "PrimaryGazeButton" : "SecondaryGazeButton"];
            DiagnosticsMapsTabButton.Style = (Style)Resources[
                selectedDiagnosticsTab == DiagnosticsTab.Maps
                    ? "PrimaryGazeButton" : "SecondaryGazeButton"];
            DiagnosticsSessionsTabButton.Style = (Style)Resources[
                selectedDiagnosticsTab == DiagnosticsTab.Sessions
                    ? "PrimaryGazeButton" : "SecondaryGazeButton"];
        }

        // Display the saved introduction session summaries.
        private void RefreshLevelZeroSessionHistory()
        {
            // Read the bounded session file once per refresh rather than
            // opening and parsing it again to obtain the total count.
            string[] history = LevelZeroHistoryLines();
            string[] recent = history.Skip(Math.Max(0, history.Length - 3))
                .Reverse().Select(x => x.Replace("\t", " | ")).ToArray();
            LevelZeroSessionCountText.Text = "LEVEL 0: " +
                history.Length + " recorded sessions";
            LevelZeroSessionHistoryText.Text = recent.Length == 0
                ? "Complete Level 0 to record dated summaries." :
                string.Join("\n", recent.Select(x => x.Split('|')[0].Trim()));
            LevelZeroSessionComparisonText.Text = recent.Length < 2
                ? "Complete Level 0 again to compare sessions." :
                "Latest and previous session:\n" +
                recent[0] + "\n" + recent[1];
        }

        // Display the export filename and schedule automatic dismissal.
        private void ShowTherapistExportConfirmation(string fileName)
        {
            HideTherapistExportConfirmation();
            TherapistExportConfirmationFilename.Text = fileName;
            TherapistExportConfirmation.Visibility = Visibility.Visible;
            therapistExportConfirmationTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(8)
            };
            therapistExportConfirmationTimer.Tick += OnTherapistExportConfirmationTick;
            therapistExportConfirmationTimer.Start();
        }

        // Dismiss the temporary export confirmation after its interval.
        private void OnTherapistExportConfirmationTick(object sender, object e)
        {
            HideTherapistExportConfirmation();
        }

        // Hide the confirmation and release its timer.
        private void HideTherapistExportConfirmation()
        {
            if (therapistExportConfirmationTimer != null)
            {
                therapistExportConfirmationTimer.Stop();
                therapistExportConfirmationTimer.Tick -= OnTherapistExportConfirmationTick;
                therapistExportConfirmationTimer = null;
            }
            TherapistExportConfirmation.Visibility = Visibility.Collapsed;
        }

        // Uses the existing gaze-button dwell and saves with no modal picker.
        // Export is strictly opt-in and does not send data anywhere.
        // Report export ===
        // Build and save the text report using the current diagnostic aggregates.
        private async void OnExportTherapistReport(object sender, RoutedEventArgs e)
        {
            if (therapistExportInProgress || stopping || exitRequested ||
                currentScreen != AppScreen.Diagnostics ||
                selectedDiagnosticsTab != DiagnosticsTab.Sessions) return;

            therapistExportInProgress = true;
            TherapistExportButton.IsEnabled = false;
            TherapistExportStatusText.Text = "Preparing your text report...";
            Windows.Storage.StorageFile createdFile = null;
            try
            {
                DateTimeOffset now = DateTimeOffset.Now;
                string contents = TherapistTextReport.Build(
                    now, trainingProgress, trainingReport, gazeProfile,
                    spatialAccuracy, spatialJitter, cursorFilter.SmoothingLevel,
                    gazeProfile.HitBoxScale, LevelOneTargetHoldMilliseconds,
                    (int)ControlDwell.TotalMilliseconds, dwellRecommendation,
                    SkillMetrics, TherapistSkillCategoryNames,
                    new[] { LevelZeroMetricValue(0), LevelZeroMetricValue(1),
                            LevelZeroMetricValue(2), LevelZeroMetricValue(3),
                            LevelZeroMetricValue(4), LevelZeroMetricValue(5) },
                    Enumerable.Range(0, 6).Select(LevelZeroExtraValue).ToArray(),
                    LastLevelZeroSessions(100), levelOneDiagnostics, levelTwoStats, dwellTargetSkills, virtualGaze);

                string name = "EyeGazeTrainer_TherapistReport_" +
                    now.ToString("yyyyMMdd_HHmmss") + ".txt";
                createdFile = await Windows.Storage.DownloadsFolder.CreateFileAsync(
                    name, Windows.Storage.CreationCollisionOption.GenerateUniqueName);
                await Windows.Storage.FileIO.WriteTextAsync(createdFile, contents,
                    Windows.Storage.Streams.UnicodeEncoding.Utf8);

                TherapistExportStatusText.Text =
                    "Saved to Downloads: " + createdFile.Name;
                if (!exitRequested && !stopping &&
                    currentScreen == AppScreen.Diagnostics)
                    ShowTherapistExportConfirmation(createdFile.Name);
            }
            catch (Exception)
            {
                // Never claim success if creating or writing the file failed.
                TherapistExportStatusText.Text =
                    "Export could not be saved. Please try again.";
                if (createdFile != null)
                {
                    try { await createdFile.DeleteAsync(); }
                    catch (Exception) { /* Ignore cleanup failure. */ }
                }
            }
            finally
            {
                therapistExportInProgress = false;
                TherapistExportButton.IsEnabled = true;
            }
        }

        // Open diagnostics and refresh the displayed measurements.
        private void OnOpenDiagnostics(object sender, RoutedEventArgs e)
        {
            if (stopping || exitRequested || currentScreen != AppScreen.Menu) return;
            HomeNoticeText.Text = "";
            ShowScreen(AppScreen.Diagnostics);
        }

        // Return to the main menu.
        private void OnBackToMenu(object sender, RoutedEventArgs e)
        {
            if (stopping || exitRequested) return;
            HomeNoticeText.Text = "";
            ShowScreen(AppScreen.Menu);
        }

        // Return to the lesson selection screen.
        private Action pendingInstructionAdvance;
        private Button instructionSkipButton;
        // All instruction pages with an existing Back control share this lifecycle.
        private void ClearInstructionSkip()
        {
            if (instructionSkipButton != null) instructionSkipButton.Content = "BACK";
            instructionSkipButton = null;
            pendingInstructionAdvance = null;
        }
        private void AdvanceSkippableInstruction()
        {
            var next = pendingInstructionAdvance;
            if (next == null || stopping || exitRequested) return;
            ClearInstructionSkip();
            StopLessonNarration();
            // A held gaze must not skip a second page or activate the newly restored Back.
            gazeControlTarget = null;
            gazeControlTriggered = false;
            buttonDwellWheel.Hide();
            requireLookAwayAfterNavigation = live;
            lastActivatedGazePosition = mostRecentRawGazePosition;
            next();
        }
        private void NarrateSkippableInstruction(string words, AppScreen screen, Button button, Action next, int minimumDisplayMilliseconds)
        {
            ClearInstructionSkip();
            instructionSkipButton = button;
            button.Content = "SKIP";
            pendingInstructionAdvance = next;
            _ = NarrateLessonAsync(words, screen, AdvanceSkippableInstruction, minimumDisplayMilliseconds);
        }
        private void OnBackToLevels(object sender, RoutedEventArgs e)
        {
            if (stopping || exitRequested) return;
            if (pendingInstructionAdvance != null && (sender == null || sender == instructionSkipButton))
            {
                AdvanceSkippableInstruction();
                return;
            }
            CancelBonusQuestionTimer();
            // An unfinished lesson does not mark the level completed.
            completed = false;
            UpdateLevelBadges();
            LevelsNoticeText.Text = "";
            ShowScreen(AppScreen.Levels);
        }

        // Target lesson startup ===
        // Prepare the target lesson and start its introduction.
        private void OnLevelOne(object sender, RoutedEventArgs e)
        {
            if (stopping || exitRequested || currentScreen != AppScreen.Levels) return;
            // A completed level stays selectable. Replay resets only the
            // current 35-target session, never the persisted completion flag.
            ShowScreen(AppScreen.Lesson);
            lessonIntroActive = true;
            ResetLesson();
            BeginLessonIntro();
        }

        // Level 1 narration uses the same Windows speech and media APIs as
        // Level 0, with independent cancellation and screen-specific callbacks.
        // Version checks prevent old audio from advancing a replayed lesson.
        private async Task NarrateLessonAsync(string words, AppScreen screen, Action next,
            int minimumDisplayMilliseconds = 0)
        {
            StopLessonNarration();
            int version = lessonNarrationVersion;
            var started = DateTimeOffset.UtcNow;
            try
            {
                lessonNarrationSynth = new SpeechSynthesizer();
                SpeechSynthesisStream stream;
                try
                {
                    string safe = System.Security.SecurityElement.Escape(words);
                    stream = await lessonNarrationSynth.SynthesizeSsmlToStreamAsync(
                        "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'>" +
                        safe + "<break time='650ms'/></speak>");
                }
                catch
                {
                    if (version != lessonNarrationVersion) return;
                    stream = await lessonNarrationSynth.SynthesizeTextToStreamAsync(words);
                }
                if (version != lessonNarrationVersion || currentScreen != screen || stopping || exitRequested)
                {
                    stream.Dispose();
                    return;
                }
                lessonNarrationStream = stream;
                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                lessonNarrationCompletion = completion;
                var player = new MediaPlayer { Volume = 1, IsMuted = false };
                lessonNarrationPlayer = player;
                player.MediaEnded += (sender, args) => completion.TrySetResult(true);
                player.MediaFailed += (sender, args) => completion.TrySetResult(false);
                player.Source = MediaSource.CreateFromStream(stream, stream.ContentType);
                player.Play();
                // Bound an unexpected missing playback event so speech failure
                // cannot strand an eye-gaze-only learner.
                // SpeechSynthesisStream has no Duration property in UWP.
                // Normal playback advances on MediaEnded; this generous
                // watchdog is only a fallback for missing media events.
                var finished = await Task.WhenAny(completion.Task, Task.Delay(TimeSpan.FromMinutes(2)));
                if (finished != completion.Task || !await completion.Task)
                    Trace("Level 1 narration failed or timed out; continuing with text.");
            }
            catch (Exception ex)
            {
                if (version == lessonNarrationVersion)
                    Trace("Level 1 narration unavailable: " + ex.GetType().Name);
            }
            if (version != lessonNarrationVersion || currentScreen != screen || stopping || exitRequested) return;
            // Keep the original minimum reading time, including on audio failure.
            int delay = Math.Max(350, minimumDisplayMilliseconds - (int)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
            await Task.Delay(delay);
            if (version != lessonNarrationVersion || currentScreen != screen || stopping || exitRequested) return;
            StopLessonNarration();
            next?.Invoke();
        }

        // Stop audio immediately on Back, screen changes, or shutdown, and
        // release all stream/player resources without touching gaze lifetime.
        private void StopLessonNarration()
        {
            lessonNarrationVersion++;
            lessonNarrationCompletion?.TrySetResult(false);
            lessonNarrationCompletion = null;
            if (lessonNarrationPlayer != null)
            {
                try { lessonNarrationPlayer.Pause(); lessonNarrationPlayer.Source = null; } catch { }
                lessonNarrationPlayer.Dispose();
                lessonNarrationPlayer = null;
            }
            if (lessonNarrationStream != null)
            {
                lessonNarrationStream.Dispose();
                lessonNarrationStream = null;
            }
            if (lessonNarrationSynth != null)
            {
                lessonNarrationSynth.Dispose();
                lessonNarrationSynth = null;
            }
        }

        // Present lesson instructions before interactive target practice.
        private void BeginLessonIntro()
        {
            LessonIntroOverlay.Visibility = Visibility.Visible;
            HideSessionProgress();
            SetLessonBackPosition(false);
            LessonBackButton.Visibility = Visibility.Visible;
            TargetRing.Visibility = Visibility.Collapsed;
            TargetBullseye.Visibility = Visibility.Collapsed;
            HideTargetDwellVisual();
            // Explain the purpose before giving task-specific directions.
            // Both pages advance only after narration (or its reading-time fallback).
            const string overview = "Welcome to Level 1. The goal is to build accurate, steady eye-gaze control. You will learn to find targets across the screen, focus on their centers, and hold your gaze to make a selection. These skills will help you use eye-gaze buttons for everyday communication and computer control.";
            const string practice = "This practice helps you improve target accuracy and learn how to keep your eyes steady while making a selection. Look directly at the center of each of the 35 targets and hold your gaze until the target is selected. Take your time.";
            LessonIntroHeading.Text = "LEVEL 1 — TARGET CONTROL";
            LessonIntroWords.Text = overview;
            if (lessonExample == null) lessonExample = new InstructionAnimation(LessonInstructionExample);
            lessonExample.Start(InstructionAnimation.Mode.Target);
            NarrateSkippableInstruction(overview, AppScreen.Lesson, LessonBackButton, () =>
            {
                LessonIntroHeading.Text = "TARGET PRACTICE";
                LessonIntroWords.Text = practice;
                lessonExample.Start(InstructionAnimation.Mode.Target);
                NarrateSkippableInstruction(practice, AppScreen.Lesson, LessonBackButton, () =>
                {
                    lessonExample.Stop();
                    lessonIntroActive = false;
                    LessonIntroOverlay.Visibility = Visibility.Collapsed;
                    LessonBackButton.Visibility = Visibility.Visible;
                    PlayPracticeStart();
                    PresentNextTarget();
                }, 16000);
            }, 20000);
        }

        // Present bonus-round instructions before the first question.
        private void BeginTriviaIntro()
        {
            bonusIntroActive = true;
            HideSessionProgress();
            BonusChoicesPanel.Visibility = Visibility.Collapsed;
            BonusFinalPanel.Visibility = Visibility.Collapsed;
            BonusIntroOverlay.Visibility = Visibility.Visible;
            BonusBackButton.Visibility = Visibility.Visible;
            // Apply the same guided, automatic transition to every future
            // mini-game; no unlearned selection action is needed.
            const string instructions = "Trivia time! This bonus round lets you practice using your new targeting skills to choose between two buttons. Look at TRUE or FALSE to answer each of the ten fun facts. Focus on the center of your chosen button until it is selected.";
            BonusIntroWords.Text = instructions;
            NarrateSkippableInstruction(instructions,
                AppScreen.Bonus, BonusBackButton, () =>
            {
                bonusIntroActive = false;
                BonusIntroOverlay.Visibility = Visibility.Collapsed;
                _ = StartBonusRoundAsync();
            }, 18000);
        }

        // Handle a lesson placeholder without pretending the lesson is implemented.
        private void OnPlaceholderLevel(object sender, RoutedEventArgs e)
        {
            if (stopping || exitRequested || currentScreen != AppScreen.Levels) return;
            var button = sender as Button;
            if (button == LevelTwoButton) { StartLevelTwo(); return; }
            LevelsNoticeText.Text = (button != null ? button.Content.ToString() : "This level") +
                " is coming soon.";
        }

        // Refresh completion indicators from saved training progress.
        private void UpdateLevelBadges()
        {
            // Level 0 uses its own persisted completion flag because the
            // introductory tutorial is not part of TrainingProgress levels 1–6.
            LevelZeroReplayButton.Content = "LEVEL 0" +
                (ShouldStartLevelZero() ? "" : "  COMPLETED");
            for (int i = 0; i < allLevelButtons.Length; i++)
            {
                bool done = trainingProgress.IsCompleted(i + 1);
                allLevelButtons[i].Content = "LEVEL " + (i + 1) +
                    (done ? "  COMPLETED" : i <= 1 ? "" : "  · SOON");
            }
        }

        // Respond to training canvas layout changes.
        private void OnCanvasSized(object sender, SizeChangedEventArgs e)
        {
            ApplyDisplaySizes();
            RepositionTarget();
        }

        // Physical display scaling ===
        // Refresh physical-size conversion after display DPI changes.
        private async void OnDisplayDpiChanged(DisplayInformation sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (exitRequested || stopping) return;
                displayScale = new DisplayScaleManager();
                ApplyDisplaySizes();
                RepositionTarget();
                if (displaySettingsVisible) ResetReferencePreview();
            });
        }

        // Apply the current physical-reference conversion to training visuals.
        private void ApplyDisplaySizes()
        {
            gazeButtonBounds.Clear();
            lastDrawnGazeCursor = new Point(double.NaN, double.NaN);
            if (displayScale == null) return;
            double size = displayScale.ToViewUnits(
                DisplayScaleManager.LevelOneDiameterMillimeters);
            targetDiameter = Math.Max(1, size);
            bullseyeDiameter = Math.Max(1, displayScale.ToViewUnits(
                DisplayScaleManager.BullseyeDiameterMillimeters));
            TargetRing.Width = targetDiameter;
            TargetRing.Height = targetDiameter;
            TargetBullseye.Width = bullseyeDiameter;
            TargetBullseye.Height = bullseyeDiameter;

            // Preserve generous minimum gaze-button sizes on small screens.
            double buttonHeight = Math.Max(76, displayScale.ToViewUnits(20));
            ExitButton.MinHeight = Math.Max(88, buttonHeight);
            LevelsMenuButton.MinHeight = Math.Max(100, buttonHeight);
            SettingsMenuButton.MinHeight = Math.Max(76, buttonHeight);
            LevelsMenuButton.MinHeight = Math.Max(76, buttonHeight);
            TdControlMenuButton.MinHeight = Math.Max(76, buttonHeight);
            DiagnosticsMenuButton.MinHeight = Math.Max(76, buttonHeight);
            if (lastSizeSuggestion != null) RenderMinimumButtonSizeGraphic(lastSizeSuggestion);
        }

        // Initialize the editable display-reference width.
        private void ResetReferencePreview()
        {
            pendingReferenceWidth = displayScale.ReferenceBarViewWidth;
            UpdateReferencePreview();
        }

        // Refresh the displayed calibration reference and its unit conversions.
        private void UpdateReferencePreview()
        {
            CalibrationReferenceBar.Width = pendingReferenceWidth;
            CalibrationStatusText.Text = displayScale.HasSavedAdjustment
                ? "Manual Calibration" : "Windows DPI";
        }

        // Open the display-reference settings panel.
        private void OnDisplaySettingsRequested(object sender, RoutedEventArgs e)
        {
            if (stopping || exitRequested || currentScreen != AppScreen.Menu) return;
            ShowScreen(AppScreen.Settings);
            ResetReferencePreview();
        }

        // Decrease/increase the real reference by the existing six DIP step.
        private void OnReferenceShorter(object sender, RoutedEventArgs e)
        {
            AdjustReferenceWidth(-6);
        }

        private void OnReferenceLonger(object sender, RoutedEventArgs e)
        {
            AdjustReferenceWidth(6);
        }

        // Persist every adjustment immediately. On failure, restore the
        // previous preview rather than indicating an unsaved value as saved.
        private void AdjustReferenceWidth(double delta)
        {
            if (!displaySettingsVisible || stopping || exitRequested) return;
            double previous = pendingReferenceWidth;
            try
            {
                double limit = Math.Max(previous, Math.Max(80, RootLayout.ActualWidth - 48));
                pendingReferenceWidth = Math.Max(30, Math.Min(limit, previous + delta));
                if (pendingReferenceWidth == previous) return;
                displayScale.SaveReferenceWidth(pendingReferenceWidth);
                UpdateReferencePreview();
                ApplyDisplaySizes();
                RepositionTarget();
            }
            catch (Exception ex)
            {
                pendingReferenceWidth = previous;
                UpdateReferencePreview();
                CalibrationStatusText.Text = "Unable to save display size. Please try again.";
                Trace("Display size save failed: " + ex.GetType().Name);
            }
        }

        private void OnResetWindowsDpi(object sender, RoutedEventArgs e)
        {
            if (!displaySettingsVisible || stopping || exitRequested) return;
            try
            {
                displayScale.ResetToWindowsDpi();
                ResetReferencePreview();
                ApplyDisplaySizes();
                RepositionTarget();
            }
            catch (Exception ex)
            {
                CalibrationStatusText.Text = "Unable to reset display size. Please try again.";
                Trace("Display DPI reset failed: " + ex.GetType().Name);
            }
        }

        // Animate the illustrative bar only while settings is visible.
        // One cycle: wide pause, smooth narrowing, exact-width hold, repeat.
        private void StartExampleBarAnimation()
        {
            StopExampleBarAnimation();
            AnimatedExampleBarScale.ScaleX = 1.8;
            exampleBarStarted = DateTimeOffset.UtcNow;
            exampleBarTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            exampleBarTimer.Tick += OnExampleBarTick;
            exampleBarTimer.Start();
        }

        private void OnExampleBarTick(object sender, object args)
        {
            if (!displaySettingsVisible || exitRequested || stopping)
            {
                StopExampleBarAnimation();
                return;
            }
            double phase = Math.Max(0, (DateTimeOffset.UtcNow - exampleBarStarted).TotalSeconds) % 4.0;
            double progress = Math.Max(0, Math.Min(1, (phase - .5) / 1.5));
            double eased = 1 - Math.Pow(1 - progress, 3);
            AnimatedExampleBarScale.ScaleX = 1.8 - .8 * eased;
        }

        private void StopExampleBarAnimation()
        {
            if (exampleBarTimer == null) return;
            exampleBarTimer.Stop();
            exampleBarTimer.Tick -= OnExampleBarTick;
            exampleBarTimer = null;
        }

        // Back returns to the menu without undoing saved adjustments.
        private void OnCancelDisplay(object sender, RoutedEventArgs e)
        {
            if (displaySettingsVisible) CloseDisplaySettings();
        }

        // Return from the display settings panel.
        private void CloseDisplaySettings()
        {
            ShowScreen(AppScreen.Menu);
        }

        // Mouse and cursor presentation ===
        // Handle the mouse-driven training interaction where allowed.
        private void OnTrainingCanvasPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (!mouseOnlyFallback || stopping || lessonIntroActive ||
                currentScreen != AppScreen.Lesson) return;
            var point = e.GetCurrentPoint(TrainingCanvas);
            if (!point.Properties.IsLeftButtonPressed) return;
            ProcessPosition(point.Position, point.Position, true);
            e.Handled = true;
        }

        // Handle mouse movement without treating it as measured raw gaze.
        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            // Mouse preview remains available only when hardware is not engaged.
            if (live || stopping || currentScreen != AppScreen.Lesson) return;
            Point canvasPoint = e.GetCurrentPoint(TrainingCanvas).Position;
            Point canvasOrigin = TrainingCanvas.TransformToVisual(this)
                                  .TransformPoint(new Point(0, 0));
            if (!mouseOnlyFallback)
            {
                UpdateCursor(new Point(canvasPoint.X + canvasOrigin.X,
                                       canvasPoint.Y + canvasOrigin.Y));
                ProcessPosition(canvasPoint, canvasPoint);
            }
        }

        // This overlay belongs to the page, not the training canvas. It cannot
        // intercept Exit Button clicks and is independent of TD Control's trace.
        // Update the rendered training cursor from a view-relative coordinate.
        private void UpdateCursor(Point viewPoint)
        {
            if (CursorOverlay.ActualWidth <= DotDiameter ||
                CursorOverlay.ActualHeight <= DotDiameter) return;
            Point origin = CursorOverlay.TransformToVisual(this)
                                        .TransformPoint(new Point(0, 0));
            double x = viewPoint.X - origin.X;
            double y = viewPoint.Y - origin.Y;
            // Clamp only the rendered cursor. This prevents boundary jitter
            // from repeatedly hiding and showing the cursor when the tracker
            // reports a position just outside the view.
            x = Clamp(x, 0, CursorOverlay.ActualWidth);
            y = Clamp(y, 0, CursorOverlay.ActualHeight);

            bool levelZero = currentScreen == AppScreen.LevelZero;
            if (levelZero)
            {
                PreviewDot.Visibility = Visibility.Collapsed;
                LevelZeroEyeCursor.Visibility = Visibility.Visible;
            }
            else
            {
                LevelZeroEyeCursor.Visibility = Visibility.Collapsed;
                PreviewDot.Visibility = Visibility.Visible;
            }

            // Visual cursor placement may skip tiny changes, but every raw
            // gaze sample still drives hit testing and diagnostic measurements.
            if (lastDrawnGazeCursorWasLevelZero == levelZero &&
                Math.Abs(lastDrawnGazeCursor.X - x) < 0.35 &&
                Math.Abs(lastDrawnGazeCursor.Y - y) < 0.35) return;
            lastDrawnGazeCursor = new Point(x, y);
            lastDrawnGazeCursorWasLevelZero = levelZero;
            if (levelZero)
            {
                Canvas.SetLeft(LevelZeroEyeCursor, Clamp(x - 56, 0,
                    CursorOverlay.ActualWidth - 112));
                Canvas.SetTop(LevelZeroEyeCursor, Clamp(y - 32.5, 0,
                    CursorOverlay.ActualHeight - 65));
            }
            else
            {
                Canvas.SetLeft(PreviewDot, Clamp(x - DotDiameter / 2, 0,
                    CursorOverlay.ActualWidth - DotDiameter));
                Canvas.SetTop(PreviewDot, Clamp(y - DotDiameter / 2, 0,
                    CursorOverlay.ActualHeight - DotDiameter));
            }
        }

        private void ProcessPosition(Point p, Point rawPoint, bool mouseClick = false)
        {
            if (completed || exitRequested || stopping ||
                currentScreen != AppScreen.Lesson || lessonIntroActive || targetDelayTimer != null) return;

            if (TrainingCanvas.ActualWidth < TargetDiameter + 24 ||
                TrainingCanvas.ActualHeight < TargetDiameter + 24 ||
                p.X < 0 || p.Y < 0 ||
                p.X > TrainingCanvas.ActualWidth ||
                p.Y > TrainingCanvas.ActualHeight)
            {
                RecordInterruptedTargetDwell(DateTimeOffset.UtcNow, false);
                TargetRing.StrokeThickness = 8;
                UpdateTargetDwellVisual(false);
                return;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (targetIndex < 0 || targetCell < 0)
            {
                PresentNextTarget();
                return;
            }

            Point center = TargetCenter();
            bool inRing = AdaptiveHitTesting.ContainsCircle(
                p, center, TargetDiameter, gazeProfile.HitBoxScale);
            if (VirtualEligible) targetCoach.Observe(rawPoint,now,inRing);
            var virtualCenter = TrainingCanvas.TransformToVisual(this).TransformPoint(center);
            var virtualPoint = TrainingCanvas.TransformToVisual(this).TransformPoint(p);
            if (inRing) ObserveVirtual(ref virtualTargetHold,targetMeasurement,VirtualGazeRecommendations.Kind.Target,
                virtualCenter,TargetDiameter,true,virtualPoint,now,LevelOneTargetHoldMilliseconds,true,
                TrainingCanvas.TransformToVisual(this).TransformPoint(rawPoint));
            else virtualGaze.Finish(ref virtualTargetHold,now,VirtualEligible);
            ObserveJitterAssistance(inRing ? targetMeasurement : null, rawPoint, p, now);
            if (live && !mouseOnlyFallback)
            {
                // Do not treat a tracker/sample gap as a failed deliberate hold.
                if ((now - targetLastSampleAt).TotalMilliseconds > 300)
                {
                    targetTrialInterrupted = true;
                    rawHoldStarted = default(DateTimeOffset);
                    targetMeasurement.CancelHold();
                }
                targetLastSampleAt = now;
                // Acquisition time is measured against the visible native
                // target boundary, without smoothing or hitbox assistance.
                bool rawInRing = AdaptiveHitTesting.ContainsCircle(rawPoint, center, TargetDiameter, 1.0);
                if (rawInRing)
                {
                    if (!targetArrivalSeconds.HasValue)
                        targetArrivalSeconds = Math.Max(0, (now - targetShownAt).TotalSeconds);
                    if (rawHoldStarted == default(DateTimeOffset)) rawHoldStarted = now;
                    if (rawHoldMisses == 0 && (now - rawHoldStarted).TotalMilliseconds >= LevelOneTargetHoldMilliseconds)
                        rawFirstHoldCompleted = true;
                }
                else if (rawHoldStarted != default(DateTimeOffset))
                {
                    if ((now - rawHoldStarted).TotalMilliseconds >= 150) rawHoldMisses++;
                    rawHoldStarted = default(DateTimeOffset);
                }
            }
            if (!inRing)
            {
                RecordInterruptedTargetDwell(now);
                UpdateTargetDwellVisual(false);
                return;
            }

            // A full 500ms uninterrupted hold is required for acquisition.
            bool acquired = mouseOnlyFallback
                ? mouseClick : targetMeasurement.Observe(rawPoint, now, true);
            if (!mouseOnlyFallback) UpdateTargetDwellVisual(inRing);
            if (!acquired) return;
            PlayPracticeSuccess();
            int coachingKind = VirtualEligible ? targetCoach.Finish(center,TargetDiameter/2,displayScale.ViewUnitsPerMillimeter,targetIndex+1) : 0;
            virtualGaze.Finish(ref virtualTargetHold,now,VirtualEligible);
            TargetRing.StrokeThickness = 8;
            UpdateTargetDwellVisual(false);
            if (live)
            {
                TargetPerformance result = targetMeasurement.Measure(
                    center, TargetDiameter * 0.5, now);
                if (!mouseOnlyFallback && (Application.Current as App)?.IsolationMode == null)
                {
                    double? jitterMm = result.JitterViewUnits.HasValue && displayScale != null
                        ? (double?)displayScale.ToMillimeters(result.JitterViewUnits.Value) : null;
                    levelOneDiagnostics.RecordTarget(targetCell, targetDirection,
                        targetTrialInterrupted ? null : targetArrivalSeconds,
                        !targetTrialInterrupted,
                        rawFirstHoldCompleted && !failedLevelOneCells.Contains(targetCell), result, jitterMm);
                }
                gazeProfile.RecordTargetPerformance(result, 1);
                dwellRecommendation.RecordCompletedHold();
                trainingReport.RecordOverall(gazeProfile.AccuracyScore);
                trainingReport.RecordAccuracy(result.Precision);
                Point canvasOriginOnPage = TrainingCanvas.TransformToVisual(RootLayout)
                    .TransformPoint(new Point(0, 0));
                spatialAccuracy.Record(
                    new Point(center.X + canvasOriginOnPage.X,
                              center.Y + canvasOriginOnPage.Y),
                    RootLayout.ActualWidth, RootLayout.ActualHeight, result.Overall);
                RecordMeasuredJitter(
                    new Point(center.X + canvasOriginOnPage.X,
                              center.Y + canvasOriginOnPage.Y), result);
                ApplyAdaptiveSmoothingAndRecord();
                UpdateAccuracyDisplay();
            }

            targetIndex++;
            UpdateTargetProgress();
            if (targetIndex >= TargetsPerLevel)
            {
                completed = true;
                // Reviewers may finish the mouse demo, but mouse clicks must
                // not certify eye-gaze completion or inflate training history.
                if (live)
                {
                    trainingProgress.MarkCompleted(1);
                    trainingReport.RecordCompletedRun();
                    if (!mouseOnlyFallback && (Application.Current as App)?.IsolationMode == null)
                        levelOneDiagnostics.CompleteRound();
                }
                Trace("Level 1 completed: 35 targets; source=" +
                      (live ? "live gaze" : "mouse"));
                UpdateLevelBadges();
                BeginBonusTransition();
                return;
            }
            ScheduleNextTarget();
            if (!SpeakTargetCoaching(coachingKind,targetIndex,AppScreen.Lesson)) SpeakTargetMilestone(targetIndex);
        }

        // Short, audio-only encouragement at each ten-target milestone.
        // Narration runs alongside practice; it does not delay the 500 ms
        // target interval, change scoring, or display instructional text.
        private void SpeakTargetMilestone(int selectedCount)
        {
            if (!targetCoach.CanPraise(selectedCount) || lessonNarrationPlayer!=null || lessonNarrationSynth!=null) return;
            string encouragement;
            switch (selectedCount)
            {
                case 10:
                    encouragement = ChooseEncouragement("L1-10",
                        "Great start! Keep going at your own pace.",
                        "Ten targets done! Take your time and keep going.",
                        "You're off to a strong start. Keep practicing at your own pace.",
                        "Nice work reaching ten! Focus on one target at a time.");
                    break;
                case 20:
                    encouragement = ChooseEncouragement("L1-20",
                        "You're making great progress. Every target is another opportunity to build control.",
                        "Twenty targets complete! Keep focusing on each new target.",
                        "Nice progress! Each selection is another chance to practice.",
                        "Well done reaching twenty. Stay steady and take your time.");
                    break;
                case 30:
                    encouragement = ChooseEncouragement("L1-30",
                        "Excellent effort! Just five targets to go. You've got this!",
                        "Thirty targets complete! Only five more to go.",
                        "You're nearly there! Take the last five at your own pace.",
                        "Great work so far! Five more targets and you've finished the round.");
                    break;
                default:
                    return;
            }
            targetCoach.MarkPraise(selectedCount);
            _ = NarrateLessonAsync(encouragement, AppScreen.Lesson, null);
        }

        // Celebrate on the lesson's existing black background, then enter the
        // dedicated bonus screen without any gaze activation or menu selection.
        // Bonus round and trivia ===
        // Present the transition from completed targets to the trivia round.
        private void BeginBonusTransition()
        {
            CancelBonusTransition();
            PlayPracticeCompletion();
            TargetRing.Visibility = Visibility.Collapsed;
            TargetBullseye.Visibility = Visibility.Collapsed;
            HideTargetDwellVisual();
            buttonDwellWheel.Hide();
            CompletionOverlay.Visibility = Visibility.Visible;
            HideSessionProgress();
            LessonBackButton.Visibility = Visibility.Collapsed;
            _ = NarrateLessonAsync("Great job! On to the bonus round!", AppScreen.Lesson,
                () => OnBonusTransitionTick(null, null), 3000);
        }

        // Advance after the transition timer expires.
        private void OnBonusTransitionTick(object sender, object e)
        {
            CancelBonusTransition();
            if (!completed || stopping || exitRequested ||
                currentScreen != AppScreen.Lesson) return;
            ShowScreen(AppScreen.Bonus);
            BeginTriviaIntro();
        }

        // Stop and release the pending bonus transition.
        private void CancelBonusTransition()
        {
            if (bonusTransitionTimer != null)
            {
                bonusTransitionTimer.Stop();
                bonusTransitionTimer.Tick -= OnBonusTransitionTick;
                bonusTransitionTimer = null;
            }
            CompletionOverlay.Visibility = Visibility.Collapsed;
            LessonBackButton.Visibility = Visibility.Visible;
        }

        // Identify whether a control represents a trivia answer.
        private bool IsBonusAnswer(Button button)
        {
            return currentScreen == AppScreen.Bonus && triviaAwaitingAnswer &&
                   (button == BonusTrueButton || button == BonusFalseButton);
        }

        // Load the trivia bank and initialize the current round.
        private async Task StartBonusRoundAsync()
        {
            if (triviaLoading) return;
            triviaLoading = true;
            triviaAnswered = 0;
            triviaCorrect = 0;
            triviaAwaitingAnswer = false;
            triviaFinishing = false;
            currentTriviaQuestion = null;
            BonusChoicesPanel.Visibility = Visibility.Collapsed;
            BonusFinalPanel.Visibility = Visibility.Collapsed;
            BonusProgressText.Text = "BONUS ROUND";
            BonusFactText.Text = "Getting your trivia ready…";
            try
            {
                await triviaBank.LoadAsync();
                if (currentScreen != AppScreen.Bonus || stopping || exitRequested) return;
                triviaBank.BeginRound();
                PlayPracticeStart();
                int startVersion = lessonNarrationVersion;
                await Task.Delay(4550);
                if (currentScreen != AppScreen.Bonus || stopping || exitRequested || startVersion != lessonNarrationVersion) return;
                NextBonusQuestion();
            }
            catch (Exception ex)
            {
                BonusProgressText.Text = "TRIVIA UNAVAILABLE";
                BonusFactText.Text = "Couldn't load the questions. Return to Levels and try again.";
                BonusChoicesPanel.Visibility = Visibility.Collapsed;
                BonusFinalPanel.Visibility = Visibility.Collapsed;
                Trace("Trivia loading failed: " + ex.GetType().Name);
                // The normal button-based navigation isn't available before the
                // player has learned it; return without requiring a click.
                StartBonusTimer(TimeSpan.FromSeconds(5), () => ShowScreen(AppScreen.Levels));
            }
            finally { triviaLoading = false; }
        }

        // Deal the next question and reset its interaction state.
        private void NextBonusQuestion()
        {
            if (currentScreen != AppScreen.Bonus || stopping || exitRequested) return;
            CancelBonusQuestionTimer();
            if (triviaAnswered >= 10)
            {
                FinishBonusRound();
                return;
            }

            try { currentTriviaQuestion = triviaBank.Draw(); }
            catch (Exception ex)
            {
                Trace("Trivia draw failed: " + ex.GetType().Name);
                FinishBonusRound();
                return;
            }
            triviaAwaitingAnswer = false;
            ShowSessionProgress(triviaAnswered, 10);
            BonusProgressText.Text = "";
            BonusFactText.Text = currentTriviaQuestion.Statement;
            BonusChoicesPanel.Visibility = Visibility.Collapsed;
            BonusFinalPanel.Visibility = Visibility.Collapsed;
            BonusTrueButton.IsEnabled = false;
            BonusFalseButton.IsEnabled = false;
            _ = NarrateLessonAsync("Question " + (triviaAnswered + 1) + " of 10. " +
                currentTriviaQuestion.Statement, AppScreen.Bonus, EnableNarratedBonusChoices, 2000);
        }

        // Reveal choices only after the spoken question; retain the same
        // full dwell and look-away requirement as the original bonus round.
        private void EnableNarratedBonusChoices()
        {
            if (currentScreen != AppScreen.Bonus || stopping || exitRequested || triviaFinishing) return;
            triviaAwaitingAnswer = true;
            BonusChoicesPanel.Visibility = Visibility.Visible;
            BonusTrueButton.IsEnabled = true;
            BonusFalseButton.IsEnabled = true;
            // Enforce a new, complete gaze dwell for each question. Do not
            // automatically select the same button on the next fact.
            gazeControlTarget = null;
            gazeControlTriggered = false;
            bonusButtonMeasurement.CancelHold();
            buttonDwellWheel.Hide();
            cursorFilter.Reset();
            requireLookAwayAfterNavigation = live;
            lastActivatedGazePosition = mostRecentRawGazePosition;
        }

        // Submit the True button selection.
        private void OnBonusTrue(object sender, RoutedEventArgs e)
        {
            SubmitBonusAnswer(true, false);
        }

        // Submit the False button selection.
        private void OnBonusFalse(object sender, RoutedEventArgs e)
        {
            SubmitBonusAnswer(false, false);
        }

        // Record the selected answer and schedule feedback; knowledge correctness is separate from gaze performance.
        private void SubmitBonusAnswer(bool selectedTrue, bool gazeActivated)
        {
            if (currentScreen != AppScreen.Bonus || !triviaAwaitingAnswer ||
                stopping || exitRequested || currentTriviaQuestion == null) return;
            triviaAwaitingAnswer = false;
            bool right = selectedTrue == currentTriviaQuestion.IsTrue;
            if (right) triviaCorrect++;
            _ = PlayTriviaOutcomeAsync(right);
            triviaAnswered++;
            ShowSessionProgress(triviaAnswered, 10);

            // Accuracy measures successful gaze-button selection, not factual
            // knowledge. Incorrect trivia answers do NOT lower or raise it.
            if (gazeActivated && live && !mouseOnlyFallback)
            {
                try
                {
                    Button button = selectedTrue ? BonusTrueButton : BonusFalseButton;
                    Point origin = button.TransformToVisual(this)
                                         .TransformPoint(new Point(0, 0));
                    Point center = new Point(origin.X + button.ActualWidth / 2,
                                             origin.Y + button.ActualHeight / 2);
                    double radius = Math.Min(button.ActualWidth, button.ActualHeight) / 2;
                    TargetPerformance performance =
                        bonusButtonMeasurement.Measure(center, radius,
                                                       DateTimeOffset.UtcNow);
                    // Transfer observations include both factual outcomes, but
                    // remain separate from the comparable circular-target metrics.
                    if ((Application.Current as App)?.IsolationMode == null)
                        levelOneDiagnostics.RecordBonus(performance,
                            performance.JitterViewUnits.HasValue && displayScale != null
                            ? (double?)displayScale.ToMillimeters(performance.JitterViewUnits.Value) : null);
                    // Preserve the original adaptive-scoring rule: wrong quiz
                    // answers are neutral. The new transfer measurement is not.
                    if (right)
                    {
                        gazeProfile.RecordTargetPerformance(performance, 1);
                        trainingReport.RecordOverall(gazeProfile.AccuracyScore);
                        trainingReport.RecordAccuracy(performance.Precision);
                        spatialAccuracy.Record(center, RootLayout.ActualWidth,
                                               RootLayout.ActualHeight, performance.Overall);
                        RecordMeasuredJitter(center, performance);
                        ApplyAdaptiveSmoothingAndRecord();
                        UpdateAccuracyDisplay();
                    }
                }
                catch (InvalidOperationException)
                {
                    // No valid settled gaze samples: do not fabricate a score.
                }
            }
            bonusButtonMeasurement.CancelHold();
            buttonDwellWheel.Hide();
            gazeControlTarget = null;
            gazeControlTriggered = false;
            BonusTrueButton.IsEnabled = false;
            BonusFalseButton.IsEnabled = false;
            BonusChoicesPanel.Visibility = Visibility.Collapsed;
            BonusProgressText.Text = right ? "CORRECT" : "INCORRECT";
            BonusFactText.Text = "Answer: " +
                (currentTriviaQuestion.IsTrue ? "TRUE" : "FALSE") +
                "\n\n" + currentTriviaQuestion.Explanation;
            _ = NarrateLessonAsync("Answer: " + (currentTriviaQuestion.IsTrue ? "True. " : "False. ") +
                currentTriviaQuestion.Explanation, AppScreen.Bonus, NextBonusQuestion, 5000);
        }

        // Present the completed round result and arrange the return to lesson selection.
        private void FinishBonusRound()
        {
            if (currentScreen != AppScreen.Bonus || triviaFinishing) return;
            triviaFinishing = true;
            if (triviaAnswered >= 10) PlayPracticeCompletion();
            triviaAwaitingAnswer = false;
            currentTriviaQuestion = null;
            BonusChoicesPanel.Visibility = Visibility.Collapsed;
            BonusFinalPanel.Visibility = Visibility.Visible;
            BonusProgressText.Text = "BONUS ROUND COMPLETE!";
            BonusFactText.Text = "";
            BonusFinalText.Text = triviaCorrect + " OUT OF " + triviaAnswered + " CORRECT!";
            string encouragement = ChooseEncouragement("L1-Final",
                "Great work completing Level One! Try the next level when available, or replay Level One for more practice. Every practice session helps build your eye-gaze skills.",
                "Well done finishing Level One! Replay this lesson to keep practicing, or try the next level when available.",
                "You've completed Level One! Keep building your skills by practicing this lesson again or moving to the next level when available.",
                "Excellent effort completing Level One! Continue at your own pace. Repeat this lesson for more practice, or explore the next level when available.");
            BonusFinalEncouragementText.Text = encouragement;
            _ = NarrateLessonAsync("Bonus round complete! " + triviaCorrect + " out of " +
                triviaAnswered + " correct! " + encouragement, AppScreen.Bonus, () =>
            {
                UpdateLevelBadges();
                LevelsNoticeText.Text = "";
                ShowScreen(AppScreen.Levels);
            }, 3000);
        }

        // Schedule a bonus-round action using the supplied delay.
        private void StartBonusTimer(TimeSpan delay, Action callback)
        {
            CancelBonusQuestionTimer();
            bonusTimerSecondsRemaining = delay.TotalSeconds;
            bonusTimerLastTick = DateTimeOffset.UtcNow;
            bonusQuestionTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };
            EventHandler<object> tick = null;
            tick = (sender, args) =>
            {
                if (bonusQuestionTimer == null) return;
                DateTimeOffset now = DateTimeOffset.UtcNow;
                double elapsed = Math.Max(0, (now - bonusTimerLastTick).TotalSeconds);
                bonusTimerLastTick = now;
                // Do not silently advance when the live gaze stream stops.
                // Mouse-only preview has no gaze device to monitor.
                bool gazeReady = !live || (gazeSubscribed &&
                    lastValidGazeSampleAt != default(DateTimeOffset) &&
                    now - lastValidGazeSampleAt <= TimeSpan.FromSeconds(1));
                if (!gazeReady) return;
                bonusTimerSecondsRemaining -= elapsed;
                if (bonusTimerSecondsRemaining > 0) return;
                bonusQuestionTimer.Stop();
                bonusQuestionTimer.Tick -= tick;
                bonusQuestionTimer = null;
                callback();
            };
            bonusQuestionTimer.Tick += tick;
            bonusQuestionTimer.Start();
        }

        // Cancel the pending question or feedback timer.
        private void CancelBonusQuestionTimer()
        {
            if (bonusQuestionTimer != null)
            {
                bonusQuestionTimer.Stop();
                bonusQuestionTimer = null;
            }
            bonusTimerSecondsRemaining = 0;
            triviaAwaitingAnswer = false;
            bonusButtonMeasurement.CancelHold();
        }

        // Score only an actual started dwell (at least 150 ms), not an
        // ordinary search across the black canvas. CancelIncompleteHold
        // clears the attempt so the same miss cannot be counted twice.
        // Hardware disconnects and intentional lesson navigation use the
        // regular CancelHold() path, which never adds a penalty.
        // Target practice and scoring ===
        // Record an eligible interrupted deliberate hold without repeated penalties.
        private void RecordInterruptedTargetDwell(DateTimeOffset now, bool audible = true)
        {
            if (!live || completed || currentScreen != AppScreen.Lesson ||
                targetIndex < 0 || targetCell < 0 || targetDelayTimer != null || lessonIntroActive)
            {
                targetMeasurement.CancelHold();
                return;
            }
            // Out-of-view samples also end a hold. Gaps are not scored as
            // misses and invalidate the comparable acquisition observation.
            if ((now - targetLastSampleAt).TotalMilliseconds > 300)
            {
                targetTrialInterrupted = true;
                targetMeasurement.CancelHold();
                return;
            }
            if (targetMeasurement.CancelIncompleteHold(now))
            {
                if (audible) PlayPracticeMistake();
                targetMisses++;
                gazeProfile.RecordIncompleteTargetDwell(1);
                dwellRecommendation.RecordInterruptedHold();
                if (gazeProfile.Acquisitions > 0)
                    trainingReport.RecordOverall(gazeProfile.AccuracyScore);
                trainingReport.RecordAccuracy(0);
                Point missedTarget = TargetCenter();
                Point offset = TrainingCanvas.TransformToVisual(RootLayout)
                    .TransformPoint(new Point(0, 0));
                spatialAccuracy.Record(
                    new Point(missedTarget.X + offset.X, missedTarget.Y + offset.Y),
                    RootLayout.ActualWidth, RootLayout.ActualHeight, 0);
                ApplyAdaptiveSmoothingAndRecord();
                UpdateAccuracyDisplay();
                if (audible)
                {
                    failedLevelOneCells.Add(targetCell);
                    failedLevelOneTargets.Enqueue(new KeyValuePair<int, Point>(targetCell, targetPosition));
                    ScheduleNextTarget();
                }
            }
        }

        // Reset target practice state for a new run.
        private void ResetLesson()
        {
            CancelTargetDelay();
            CancelBonusTransition();
            targetIndex = -1;
            targetCell = -1;
            completed = false;
            hasPreviousTargetPosition = false;
            remainingTargetCells.Clear();
            failedLevelOneTargets.Clear();
            failedLevelOneCells.Clear();
            remainingTargetCells.AddRange(Enumerable.Range(0, TargetsPerLevel));
            Array.Clear(plannedDirections, 0, plannedDirections.Length);
            levelOneDiagnostics.BeginRound();
            targetCoach.Begin();
            SetLessonBackPosition(false);
            HideSessionProgress();
            targetMeasurement.CancelHold();
            TargetRing.StrokeThickness = 8;
            HideTargetDwellVisual();
            TargetRing.Visibility = Visibility.Collapsed;
            TargetBullseye.Visibility = Visibility.Collapsed;
            cursorFilter.Reset();
            ApplyAdaptiveSmoothingAndRecord();
            // The first trial is started only after the intro is dismissed.
        }

        // Refresh the displayed training performance values.
        private void UpdateAccuracyDisplay()
        {
            // Only the persisted composite score is shown to the learner.
            // Component metrics still drive the adaptive smoothing/hitbox.
            AccuracyText.Text = gazeProfile.Acquisitions == 0
                ? "ACCURACY —"
                : "ACCURACY " + Math.Round(gazeProfile.AccuracyScore) + "%";
        }

        // Grid placement and pacing ===
        // Map each target center to the actual full-screen 7 x 5 grid.
        // Edge cells retain a fully visible circle and radial wheel, even when
        // the original wide edge inset must be reduced to reach their centers.
        private Point TargetCenter()
        {
            double w = TrainingCanvas.ActualWidth, h = TrainingCanvas.ActualHeight;
            int row = Math.Max(0, targetCell) / SpatialAccuracyMap.Columns;
            int col = Math.Max(0, targetCell) % SpatialAccuracyMap.Columns;
            double cw = w / SpatialAccuracyMap.Columns, ch = h / SpatialAccuracyMap.Rows;
            double inset = Math.Max(TargetDiameter * 0.5 + 4, Math.Min(46, Math.Min(cw, ch) - 4));
            double left = Math.Max(inset, col * cw + 1);
            double right = Math.Min(w - inset, (col + 1) * cw - 1);
            double top = Math.Max(inset, row * ch + 1);
            double bottom = Math.Min(h - inset, (row + 1) * ch - 1);
            return new Point(Clamp(targetPosition.X * w, left, Math.Max(left, right)),
                Clamp(targetPosition.Y * h, top, Math.Max(top, bottom)));
        }

        // Classify the intended center-to-center displacement in view units.
        // Index order matches the persisted diagnostic: R, DR, D, DL, L, UL, U, UR.
        private int DirectionTo(Point from, Point to)
        {
            double dx = (to.X - from.X) * TrainingCanvas.ActualWidth;
            double dy = (to.Y - from.Y) * TrainingCanvas.ActualHeight;
            if (Math.Abs(dx) + Math.Abs(dy) < .001) return -1;
            return ((int)Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) + 8) % 8;
        }

        // Sample only unvisited cells; favor underrepresented directions and
        // meaningful travel distances, but randomize ties and within-cell points.
        private void PickRandomTarget()
        {
            if (remainingTargetCells.Count == 0) return;
            int chosen = remainingTargetCells[0], bestDirection = -1;
            Point chosenPoint = new Point();
            double best = double.NegativeInfinity;
            foreach (int cell in remainingTargetCells)
            {
                int row = cell / SpatialAccuracyMap.Columns, col = cell % SpatialAccuracyMap.Columns;
                Point candidate = new Point((col + .2 + .6 * placementRandom.NextDouble()) / SpatialAccuracyMap.Columns,
                    (row + .2 + .6 * placementRandom.NextDouble()) / SpatialAccuracyMap.Rows);
                int direction = hasPreviousTargetPosition ? DirectionTo(previousTargetPosition, candidate) : -1;
                double dx = candidate.X - previousTargetPosition.X, dy = candidate.Y - previousTargetPosition.Y;
                double score = placementRandom.NextDouble();
                if (direction >= 0) score += -4 * plannedDirections[direction] + Math.Sqrt(dx * dx + dy * dy);
                if (score > best)
                {
                    best = score; chosen = cell; chosenPoint = candidate; bestDirection = direction;
                }
            }
            targetCell = chosen;
            remainingTargetCells.Remove(chosen);
            targetPosition = chosenPoint;
            // Use actual clamped target centers for directional diagnostics.
            Point actual = TargetCenter();
            Point normalized = new Point(actual.X / TrainingCanvas.ActualWidth, actual.Y / TrainingCanvas.ActualHeight);
            targetDirection = hasPreviousTargetPosition ? DirectionTo(previousTargetPosition, normalized) : -1;
            if (targetDirection >= 0) plannedDirections[targetDirection]++;
            previousTargetPosition = normalized;
            hasPreviousTargetPosition = true;
        }

        // Keep Back accessible without covering an upper-left grid target.
        // Move it to the opposite side only when the target overlaps its zone.
        // Re-arm gaze after relocation to prevent an accidental navigation.
        private void SetLessonBackPosition(bool right)
        {
            if (backOnRight == right) return;
            backOnRight = right;
            LessonBackButton.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            LessonBackButton.Margin = right ? new Thickness(0, 16, 20, 0) : new Thickness(20, 16, 0, 0);
            gazeButtonBounds.Clear();
            gazeControlTarget = null;
            gazeControlTriggered = false;
            buttonDwellWheel.Hide();
            requireLookAwayAfterNavigation = live;
            lastActivatedGazePosition = mostRecentRawGazePosition;
        }

        // Start timing only when the actual target is revealed, never during
        // the introduction, blank interval, or previous target's dwell.
        private void PresentNextTarget()
        {
            targetCoach.ResetHold();
            virtualTargetHold = null;
            if (stopping || exitRequested || completed || lessonIntroActive ||
                currentScreen != AppScreen.Lesson || (remainingTargetCells.Count == 0 && failedLevelOneTargets.Count == 0) ||
                TrainingCanvas.ActualWidth < TargetDiameter + 24 ||
                TrainingCanvas.ActualHeight < TargetDiameter + 24) return;
            if (targetIndex < 0) targetIndex = 0;
            if (remainingTargetCells.Count > 0) PickRandomTarget();
            else
            {
                var retry = failedLevelOneTargets.Dequeue();
                targetCell = retry.Key;
                targetPosition = retry.Value;
                targetDirection = hasPreviousTargetPosition ? DirectionTo(previousTargetPosition, targetPosition) : -1;
                previousTargetPosition = targetPosition;
                hasPreviousTargetPosition = true;
            }
            Point center = TargetCenter();
            double radius = Math.Max(TargetDiameter * .5, 46);
            double backWidth = Math.Max(LessonBackButton.ActualWidth, LessonBackButton.MinWidth);
            double backHeight = Math.Max(LessonBackButton.ActualHeight, LessonBackButton.MinHeight);
            bool topOverlap = center.Y - radius < backHeight + 20;
            bool leftOverlap = center.X - radius < backWidth + 24;
            SetLessonBackPosition(topOverlap && leftOverlap);
            cursorFilter.EndHold();
            targetShownAt = targetLastSampleAt = DateTimeOffset.UtcNow;
            targetArrivalSeconds = null;
            targetTrialInterrupted = false;
            targetMisses = 0;
            rawHoldStarted = default(DateTimeOffset);
            rawHoldMisses = 0;
            rawFirstHoldCompleted = false;
            targetMeasurement.BeginTarget(targetShownAt);
            RepositionTarget();
        }

        // Hide both visuals and clear the hold for exactly one independent
        // 500 ms UI timer interval; gaze samples cannot select a hidden target.
        private void ScheduleNextTarget()
        {
            CancelTargetDelay();
            cursorFilter.EndHold();
            targetCell = -1;
            targetMeasurement.CancelHold();
            TargetRing.Visibility = Visibility.Collapsed;
            TargetBullseye.Visibility = Visibility.Collapsed;
            HideTargetDwellVisual();
            targetDelayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(InterTargetDelayMilliseconds) };
            targetDelayTimer.Tick += OnTargetDelayElapsed;
            targetDelayTimer.Start();
        }

        private void OnTargetDelayElapsed(object sender, object args)
        {
            CancelTargetDelay();
            PresentNextTarget();
        }

        // Cancel delayed presentation on navigation, replay or shutdown.
        private void CancelTargetDelay()
        {
            if (targetDelayTimer == null) return;
            targetDelayTimer.Stop();
            targetDelayTimer.Tick -= OnTargetDelayElapsed;
            targetDelayTimer = null;
        }

        // Fill represents completed targets, not the current target dwell.
        // Remains visible during the blank interval and recalculates on resize.
        private double sessionProgressFraction;
        // Shared visual-only progress API for every current and future practice/game.
        private void ShowSessionProgress(double completed, double total)
        {
            sessionProgressFraction = total > 0 ? Math.Max(0, Math.Min(1, completed / total)) : 0;
            SessionProgressBar.Visibility = Visibility.Visible;
            RenderSessionProgress();
        }
        private void RenderSessionProgress()
        {
            double width = Math.Max(0, SessionProgressBar.ActualWidth * sessionProgressFraction);
            if (Math.Abs(SessionProgressFill.Width - width) >= .01)
                SessionProgressFill.Width = width;
        }
        private void HideSessionProgress()
        {
            SessionProgressBar.Visibility = Visibility.Collapsed;
            sessionProgressFraction = 0;
            RenderSessionProgress();
        }
        private void UpdateTargetProgress()
        {
            if (currentScreen == AppScreen.Lesson && !lessonIntroActive)
                ShowSessionProgress(targetIndex, TargetsPerLevel);
        }


        // Apply the current target position to its visual controls.
        private void RepositionTarget()
        {
            if (currentScreen != AppScreen.Lesson || targetIndex < 0 || targetCell < 0 ||
                targetDelayTimer != null || lessonIntroActive || completed || TrainingCanvas.ActualWidth < TargetDiameter + 24 ||
                TrainingCanvas.ActualHeight < TargetDiameter + 24)
            {
                TargetRing.Visibility = Visibility.Collapsed;
                TargetBullseye.Visibility = Visibility.Collapsed;
                HideTargetDwellVisual();
                return;
            }

            Point center = TargetCenter();
            UpdateTargetProgress();
            TargetRing.Width = TargetRing.Height = TargetDiameter;
            Canvas.SetLeft(TargetRing, center.X - TargetDiameter / 2);
            Canvas.SetTop(TargetRing, center.Y - TargetDiameter / 2);
            Canvas.SetLeft(TargetBullseye, center.X - bullseyeDiameter / 2);
            Canvas.SetTop(TargetBullseye, center.Y - bullseyeDiameter / 2);
            TargetRing.Visibility = Visibility.Visible;
            TargetBullseye.Visibility = Visibility.Visible;
            UpdateTargetDwellVisual(false);
        }

        // Reuses SharedButtonDwellWheel rather than a separate custom arc
        // or numeric countdown. Target completion is 500ms; button
        // completion continues to use its own 1500ms dwell.
        // Refresh the target's shared radial dwell indicator.
        private void UpdateTargetDwellVisual(bool inside)
        {
            // Level 1 trains direct target acquisition without visible dwell
            // feedback. Keep the measurement/hold logic and shared wheel
            // elsewhere unchanged.
            HideTargetDwellVisual();
        }

        private void HideTargetDwellVisual()
        {
            targetDwellWheel.Hide();
        }

        // Restrict a numeric value to the supplied bounds.
        private static double Clamp(double value, double min, double max)
        {
            return Math.Max(min, Math.Min(max, value));
        }

        // Shutdown and isolation lifecycle ===
        // Cancel the diagnostic-only automatic-exit timer.
        private void StopIsolationTimer()
        {
            if (isolationTimer == null) return;
            isolationTimer.Stop();
            isolationTimer.Tick -= OnIsolationElapsed;
            isolationTimer = null;
        }

        // Record isolation state and invoke the shared exit sequence.
        private void OnIsolationElapsed(object sender, object e)
        {
            StopIsolationTimer();
            Trace("ISOLATION automatic exit; mode=" + (Application.Current as App)?.IsolationMode + "; live=" + live + "; mouse=" + mouseOnlyFallback + "; watcher=" + watcherStarted + "; source=" + (gazeSource != null) + "; subscribed=" + gazeSubscribed + "; eventReceived=" + isolationSampleSeen);
            OnExitRequested(null, null);
        }

        // Stop training activity and begin orderly resource cleanup before navigating away.
        private void OnExitRequested(object sender, RoutedEventArgs e)
        {
            if (exitRequested || stopping) return;
            exitRequested = true;
            StopInstructionExamples();
            ClearInstructionSkip();
            virtualButtonHold = virtualTargetHold = null; virtualGaze.Flush();
            StopLevelTwo();
            StopExampleBarAnimation();
            StopLessonNarration();
            StopIsolationTimer();
            Trace("EXIT SELECTED; live=" + live + "; mouse=" + mouseOnlyFallback + "; subscribed=" + gazeSubscribed + "; watcherStarted=" + watcherStarted);
            Trace("BEGIN stop startup timer");
            StopStartupDiscoveryTimer();
            Trace("END stop startup timer; BEGIN flush practice time");
            trainingReport.FlushPracticeTime();
            Trace("END flush practice time; BEGIN dismiss notice and stop Level 0");
            DismissNoTrackerNotice();
            StopLevelZero();
            Trace("END stop Level 0; BEGIN stop practice and bonus timers");
            CancelTargetDelay();
            HideTherapistExportConfirmation();
            if (practiceTimer != null)
            {
                practiceTimer.Stop();
                practiceTimer.Tick -= OnPracticeTimerTick;
                practiceTimer = null;
            }
            CancelBonusTransition();
            CancelBonusQuestionTimer();
            LessonIntroOverlay.Visibility = Visibility.Collapsed;
            BonusIntroOverlay.Visibility = Visibility.Collapsed;
            lessonIntroActive = false;
            bonusIntroActive = false;
            displaySettingsVisible = false;
            targetMeasurement.CancelHold();
            HideTargetDwellVisual();
            cursorFilter.Reset();
            buttonDwellWheel.Hide();
            ExitButton.IsEnabled = false;
            SettingsExitButton.IsEnabled = false;
            Trace("END stop timers and reset UI; EXIT requested; source active=" + live);
            if (live && (!mouseOnlyFallback || gazeSubscribed)) BeginCleanup();
            else NavigateToCleanExit();
        }

        // Start staged gaze resource release on the UI thread.
        private void BeginCleanup()
        {
            if (!live || stopping) return;
            stopping = true;
            Trace("BEGIN staged cleanup; subscribed=" + gazeSubscribed + "; watcherStarted=" + watcherStarted);
            ExitButton.IsEnabled = false;
            SettingsExitButton.IsEnabled = false;
            LiveStatusText.Text = "Closing EyeGazeTrainer…";
            cleanupStage = 0;
            cleanupTimer = new DispatcherTimer();
            // Preserve the release order without the former 3-second
            // diagnostic pause between stages. Allow the UI dispatcher one
            // brief turn between steps rather than blocking the UI thread.
            cleanupTimer.Interval = TimeSpan.FromMilliseconds(100);
            cleanupTimer.Tick += OnCleanupTick;
            CleanupNextStage(); // first stage immediately
            cleanupTimer.Start();
        }

        // Advance one stage of the asynchronous shutdown sequence.
        private void OnCleanupTick(object sender, object e)
        {
            CleanupNextStage();
        }

        // Unsubscribe gaze events, release any legacy watcher, drop references and finish cleanup in order.
        private void CleanupNextStage()
        {
            var phase = cleanupStage;
            string phaseName;
            switch (phase)
            {
                case 0: phaseName = "unsubscribe GazeMoved"; break;
                case 1: phaseName = "stop watcher"; break;
                case 2: phaseName = "remove watcher handlers"; break;
                case 3: phaseName = "drop local references"; break;
                default:
                    cleanupTimer.Stop();
                    cleanupTimer.Tick -= OnCleanupTick;
                    cleanupTimer = null;
                    stopping = false;
                    live = false;
                    watcherStarted = false;
                    gazeSubscribed = false;
                    LiveStatusText.Text =
                        "Returning to your computer…";
                    Trace("FINISHED staged cleanup; TD Control status not verified");
                    if (exitRequested)
                    {
                        Trace("Cleanup complete; navigating off gaze page before exit");
                        NavigateToCleanExit();
                    }
                    return;
            }
            Trace("BEGIN " + phaseName);
            LiveStatusText.Text = "Closing EyeGazeTrainer…";
            try
            {
                switch (phase)
                {
                    case 0:
                        if (gazeSubscribed && gazeSource != null)
                            gazeSource.GazeMoved -= OnGazeMoved;
                        gazeSubscribed = false;
                        break;
                    case 1:
                        if (watcher != null && watcherStarted)
                            watcher.Stop();
                        watcherStarted = false;
                        break;
                    case 2:
                        if (watcher != null)
                        {
                            watcher.Added -= OnDeviceAdded;
                            watcher.Updated -= OnDeviceUpdated;
                            watcher.Removed -= OnDeviceRemoved;
                            // Added by mouse-fallback detection; must release
                            // during normal gaze shutdown too. Otherwise a
                            // watcher callback can outlive the closing page.
                            watcher.EnumerationCompleted -= OnTrackerEnumerationCompleted;
                        }
                        break;
                    case 3:
                        gazeSource = null;
                        watcher = null;
                        break;
                }
                Trace("END " + phaseName);
                cleanupStage++;
            }
            catch (Exception ex)
            {
                Trace("ERROR " + phaseName + ": " + ex);
                LiveStatusText.Visibility = Visibility.Visible;
                LiveStatusText.Text = "HALTED at " + phaseName +
                    ". Helper assistance needed; do not close.";
                cleanupTimer.Stop();
                // Do not navigate or exit after a failed cleanup.
                exitRequested = false;
                ExitButton.IsEnabled = true;
                SettingsExitButton.IsEnabled = true;
            }
        }

        private bool cleanExitNavigationPending;

        // Await the companion's restoration acknowledgement before entering the gaze-free closing view.
        private async void NavigateToCleanExit()
        {
            if (cleanExitNavigationPending) return;
            cleanExitNavigationPending = true;
            // Mouse mode has no companion and must not run gaze handoff tasks.
            if (!mouseOnlyFallback)
            {
                var app = Application.Current as App;
                if (app != null) await app.RequestOverlayRestorationAsync();
            }
            // Based on the successful observed Back -> X run, not a safety guarantee.
            Trace("BEGIN navigation away from gaze page");
            try
            {
                bool navigated = Frame.Navigate(typeof(MainPage), mouseOnlyFallback && !directGazeAttempted && (Application.Current as App)?.IsolationMode == null
                    ? "EXIT_NO_GAZE_DIAGNOSTIC" : "EXIT_AFTER_GAZE_CLEANUP");
                Trace("END navigation; result=" + navigated);
                if (!navigated)
                {
                    cleanExitNavigationPending = false;
                    Trace("ERROR navigation returned false; exit cancelled");
                    LiveStatusText.Visibility = Visibility.Visible;
                LiveStatusText.Text = "Unable to navigate; app remains open.";
                    exitRequested = false;
                    ExitButton.IsEnabled = true;
                }
            }
            catch (Exception ex)
            {
                cleanExitNavigationPending = false;
                Trace("ERROR navigation: " + ex);
                LiveStatusText.Visibility = Visibility.Visible;
                LiveStatusText.Text = "Navigation failed; app remains open.";
                exitRequested = false;
                ExitButton.IsEnabled = true;
            }
        }

        // Write trainer diagnostic messages through the application lifecycle trace.
        private void Trace(string message)
        {
            App.TraceLifecycle("TRAINER | " + message);
            if (string.IsNullOrEmpty(tracePath)) return;
            try
            {
                File.AppendAllText(tracePath, DateTimeOffset.Now.ToString("O") +
                    " | " + message + "\r\n");
            }
            catch (Exception ex)
            {
                LiveStatusText.Text = "Trace failed: " + ex.GetType().Name;
            }
        }

        // Detach view callbacks, restore the local pointer and release remaining page resources.
        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            ClearInstructionSkip();
            ReleaseButtonSounds();
            virtualButtonHold = virtualTargetHold = null; virtualGaze.Flush();
            StopLevelTwo();
            StopExampleBarAnimation();
            StopLessonNarration();
            StopIsolationTimer();
            CancelTargetDelay();
            Trace("BEGIN OnNavigatedFrom");
            // Navigation follows staged gaze release; make the Windows arrow
            // available again on the gaze-free closing page and desktop.
            Window.Current.Activated -= OnTrainerWindowActivated;
            if (!mouseOnlyFallback) RestoreWindowsPointerCursor();
            Trace("END cursor restoration");
            StopStartupDiscoveryTimer();
            if (startupSplashTimer != null)
            {
                startupSplashTimer.Stop();
                startupSplashTimer.Tick -= OnStartupSplashElapsed;
                startupSplashTimer = null;
            }
            RootLayout.SizeChanged -= OnGazeLayoutSizeChanged;
            gazeButtonBounds.Clear();
            trainingReport.FlushPracticeTime();
            StopNoTrackerNoticeTimer();
            StopLevelZero();
            HideTherapistExportConfirmation();
            if (practiceTimer != null)
            {
                practiceTimer.Stop();
                practiceTimer.Tick -= OnPracticeTimerTick;
                practiceTimer = null;
            }
            CancelBonusTransition();
            CancelBonusQuestionTimer();
            if (displayInformation != null)
            {
                displayInformation.DpiChanged -= OnDisplayDpiChanged;
                displayInformation = null;
            }
            Trace("Page OnNavigatedFrom; gaze active=" + live +
                  " cleanup stage=" + cleanupStage + " exit requested=" + exitRequested);
            base.OnNavigatedFrom(e);
            Trace("END OnNavigatedFrom");
        }
    }
}
