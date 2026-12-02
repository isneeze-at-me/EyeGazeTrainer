// Shared, non-interactive instruction illustration; no access to live gaze or scoring.
using System;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace EyeGazeApiViability
{
    internal sealed class InstructionAnimation
    {
        internal enum Mode { Discover, Vertical, Horizontal, DiagonalDown, DiagonalUp, Circles, Pursuit, Home, Target, Hold, Cancel, Repeat }
        private readonly Canvas host;
        private readonly Canvas scene = new Canvas { Width=440, Height=200, IsHitTestVisible=false };
        private readonly Canvas eye = new Canvas { Width=36, Height=24, IsHitTestVisible=false };
        private readonly Canvas eyeLook = new Canvas { Width=36, Height=24, IsHitTestVisible=false };
        private double lastEyeX, lastEyeY;
        private bool eyePositionKnown;
        private readonly Canvas target = new Canvas { Width=112, Height=112, IsHitTestVisible=false };
        private readonly Ellipse targetCircle;
        private readonly Ellipse bullseye;
        private readonly TextBlock home;
        private readonly Path guide;
        private readonly TextBlock caption;
        private readonly SharedButtonDwellWheel wheel;
        private readonly DispatcherTimer timer;
        private DateTimeOffset started;
        private Mode mode;
        private static SolidColorBrush Brush(Color color) { return new SolidColorBrush(color); }
        private static void Place(FrameworkElement item,double x,double y) { Canvas.SetLeft(item,x); Canvas.SetTop(item,y); }
        private static void Add(Canvas parent,FrameworkElement item,double x,double y) { Place(item,x,y); parent.Children.Add(item); }
        internal InstructionAnimation(Canvas host)
        {
            this.host=host;
            host.IsHitTestVisible=false;
            host.Children.Add(scene);
            guide=new Path { Stroke=Brush(Color.FromArgb(255,105,230,255)), StrokeThickness=3, Opacity=.65 };
            scene.Children.Add(guide);
            targetCircle=new Ellipse { Width=112,Height=112,Fill=Brush(Color.FromArgb(255,38,91,150)),Stroke=Brush(Colors.Gold),StrokeThickness=3 };
            Add(target,targetCircle,0,0);
            bullseye=new Ellipse { Width=14,Height=14,Fill=Brush(Colors.White),Stroke=Brush(Color.FromArgb(255,13,37,59)),StrokeThickness=2 };
            Add(target,bullseye,49,49);
            home=new TextBlock { Text="⌂",FontSize=56,Foreground=Brush(Colors.White),FontWeight=Windows.UI.Text.FontWeights.Bold,Width=112,TextAlignment=TextAlignment.Center };
            Add(target,home,0,14);
            scene.Children.Add(target);
            wheel=new SharedButtonDwellWheel(scene);
            Add(eye,new Ellipse { Width=36,Height=24,Fill=Brush(Colors.White),Stroke=Brush(Colors.Black),StrokeThickness=1.5 },0,0);
            Add(eyeLook,new Ellipse { Width=16,Height=16,Fill=Brush(Colors.DodgerBlue) },10,4);
            Add(eyeLook,new Ellipse { Width=8,Height=8,Fill=Brush(Colors.Black) },14,8);
            Add(eyeLook,new Ellipse { Width=3,Height=3,Fill=Brush(Colors.White) },15,8);
            Add(eye,eyeLook,0,0);
            Canvas.SetZIndex(eye,101); scene.Children.Add(eye);
            caption=new TextBlock { Width=440,FontFamily=new FontFamily("Comic Sans MS"),FontSize=22,
                FontWeight=Windows.UI.Text.FontWeights.Bold,Foreground=Brush(Colors.White),TextAlignment=TextAlignment.Center };
            Add(scene,caption,0,170);
            timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(33) };
            timer.Tick+=(sender,args)=>Draw(DateTimeOffset.UtcNow);
        }
        internal void Start(Mode value)
        {
            mode=value; started=DateTimeOffset.UtcNow;
            eyePositionKnown=false;
            targetCircle.Stroke=Brush(Colors.Gold);
            host.Visibility=Visibility.Visible;
            Draw(started);
            timer.Start();
        }
        internal void Stop()
        {
            timer.Stop(); wheel.Hide(); host.Visibility=Visibility.Collapsed;
        }
        internal static double Ease(double t)
        {
            t=Math.Max(0,Math.Min(1,t));
            return t*t*(3-2*t);
        }
        internal static void Look(Canvas look,double dx,double dy)
        {
            // Translate iris, pupil and glint together; keep inside eye white.
            double magnitude=Math.Sqrt(dx*dx+dy*dy);
            double scale=magnitude>0 ? Math.Min(1,magnitude/5)/magnitude : 0;
            Place(look,6*dx*scale,3*dy*scale);
        }
        private void EyeAt(double x,double y)
        {
            Look(eyeLook,eyePositionKnown?x-lastEyeX:0,eyePositionKnown?y-lastEyeY:0);
            Place(eye,x-18,y-12);
            lastEyeX=x; lastEyeY=y; eyePositionKnown=true;
        }
        private void TargetAt(double x,double y) { Place(target,x-56,y-56); }
        private void Text(string value) { if(caption.Text!=value) caption.Text=value; }
        private void Draw(DateTimeOffset now)
        {
            double ms=Math.Max(0,(now-started).TotalMilliseconds);
            double angle=ms/2800*2*Math.PI;
            double wave=Math.Sin(angle);
            bool motion=(int)mode<=(int)Mode.Pursuit;
            guide.Visibility=Visibility.Collapsed;
            target.Visibility=motion&&mode!=Mode.Pursuit?Visibility.Collapsed:Visibility.Visible;
            home.Visibility=mode==Mode.Home?Visibility.Visible:Visibility.Collapsed;
            bullseye.Visibility=mode==Mode.Home?Visibility.Collapsed:Visibility.Visible;
            if(motion)
            {
                wheel.Hide();
                double x=220,y=84;
                switch(mode)
                {
                    case Mode.Vertical: y+=65*wave; LineGuide(220,19,220,149); Text("LOOK UP AND DOWN"); break;
                    case Mode.Horizontal: x+=170*wave; LineGuide(50,84,390,84); Text("LOOK LEFT AND RIGHT"); break;
                    case Mode.DiagonalDown: x+=160*wave; y+=65*wave; LineGuide(60,19,380,149); Text("FOLLOW THE DIAGONAL"); break;
                    case Mode.DiagonalUp: x+=160*wave; y-=65*wave; LineGuide(60,149,380,19); Text("FOLLOW THE DIAGONAL"); break;
                    case Mode.Circles:
                        x+=65*Math.Cos(angle); y+=65*Math.Sin(angle);
                        guide.Data=new EllipseGeometry { Center=new Point(220,84),RadiusX=65,RadiusY=65 }; guide.Visibility=Visibility.Visible;
                        Text("MOVE IN A CIRCLE"); break;
                    case Mode.Pursuit:
                        x+=135*Math.Sin(angle*.7); y+=22*Math.Cos(angle);
                        TargetAt(x,y); Text("FOLLOW THE MOVING TARGET"); break;
                    default: x+=160*Math.Sin(angle*.7); y+=60*Math.Sin(angle*1.3); Text("LOOK AROUND THE SCREEN"); break;
                }
                EyeAt(x,y); return;
            }
            if (mode == Mode.Target)
            {
                // Show successive target acquisitions, with a visible eye
                // approach followed by the actual 500 ms steady hold. No
                // dwell wheel: the example matches Level 1 practice.
                const double cycleMs = 2400;
                double t1 = ms % cycleMs;
                bool right = ((long)(ms / cycleMs) % 2) == 0;
                double from = right ? 90 : 350, to = right ? 350 : 90;
                double fraction = Math.Min(1, t1 / 600);
                double eased = fraction*fraction*(3-2*fraction);
                bool selected = t1 >= 1100;
                TargetAt(to,84);
                target.Visibility = selected ? Visibility.Collapsed : Visibility.Visible;
                targetCircle.Stroke = Brush(Colors.Gold);
                EyeAt(from+(to-from)*eased,84);
                wheel.Hide();
                Text(t1 < 600 ? "LOOK AT THE TARGET" : selected ? "SUCCESS!" : "HOLD YOUR GAZE");
                return;
            }
            // Deliberate acquisition and release travel are visual-only.
            // The hold starts only once the eye reaches the target center.
            double duration=mode==Mode.Hold?2000:mode==Mode.Cancel?1500:mode==Mode.Repeat?1000:1500;
            const double approach=500, release=350, awayPause=500;
            double cycle=mode==Mode.Repeat?500+600+350+500+500+1000+900+350:
                mode==Mode.Cancel?500+900+350+900:approach+duration+900+release;
            double t=ms%cycle;
            double progress=0,xEye=390;
            bool success=false;
            if(t<approach)
            {
                xEye=390-170*Ease(t/approach);
                Text(mode==Mode.Home?"LOOK AT HOME":"LOOK AT THE TARGET");
            }
            else if(mode==Mode.Repeat)
            {
                double phase=t-approach;
                if(phase<600) { xEye=220; progress=phase/1000; Text("START DWELL"); }
                else if(phase<600+release) { xEye=220+170*Ease((phase-600)/release); Text("LOOK AWAY BEFORE COMPLETION"); }
                else if(phase<600+release+awayPause) { xEye=390; Text("SELECTION CANCELLED"); }
                else if(phase<600+release+awayPause+approach)
                { xEye=390-170*Ease((phase-600-release-awayPause)/approach); Text("RETURN TO THE TARGET"); }
                else
                {
                    double hold=phase-600-release-awayPause-approach;
                    if(hold<duration) { xEye=220; progress=hold/duration; Text("COMPLETE DWELL"); }
                    else { success=true; progress=1; xEye=220+170*Ease((hold-duration-900)/release); Text("SUCCESS!"); }
                }
            }
            else if(mode==Mode.Cancel)
            {
                double phase=t-approach;
                if(phase<900) { xEye=220; progress=phase/duration; Text("START DWELL"); }
                else { xEye=220+170*Ease((phase-900)/release); Text("LOOK AWAY — SELECTION CANCELLED"); }
            }
            else
            {
                double phase=t-approach;
                if(phase<duration) { xEye=220; progress=phase/duration; Text("HOLD YOUR GAZE"); }
                else { success=true; progress=1; xEye=220+170*Ease((phase-duration-900)/release); Text("SUCCESS!"); }
            }
            TargetAt(220,84);
            targetCircle.Stroke=Brush(success?Colors.LimeGreen:Colors.Gold);
            EyeAt(xEye,84);
            wheel.PresentAt(new Point(220,84),progress);
        }
        private void LineGuide(double x1,double y1,double x2,double y2)
        {
            guide.Data=new LineGeometry { StartPoint=new Point(x1,y1),EndPoint=new Point(x2,y2) };
            guide.Visibility=Visibility.Visible;
        }
    }
}
