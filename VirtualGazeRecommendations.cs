// Shared virtual dwell/size evidence. No raw coordinates are persisted.
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Foundation;
using Windows.Storage;

namespace EyeGazeApiViability
{
    internal sealed class VirtualGazeRecommendations
    {
        private const int Cells = 35, Sizes = 76, Keep = 24;
        private const string Prefix = "VirtualGaze.V1.";
        internal enum Kind { Target, Button, Cancel, Release }
        internal sealed class Trial
        {
            internal Kind Type;
            internal int Cell, Limit, MaxSize;
            internal readonly int[] Best = new int[Sizes];
        }
        internal sealed class Hold
        {
            internal Trial Data;
            internal object Key;
            internal DateTimeOffset Last, Started;
            internal readonly DateTimeOffset[] Starts = new DateTimeOffset[Sizes];
            internal Point Center;
            internal double Scale;
            internal DateTimeOffset LastPlotSample;
            internal readonly List<Point> Plot = new List<Point>();
        }
        private readonly List<Trial>[,] history = new List<Trial>[Cells,4];
        private readonly bool[,] dirty = new bool[Cells,4];
        private int pending;
        // Bounded, quantized target-relative settled offsets; never store screen coordinates or timestamps.
        private const int PlotLimit = 180;
        private const int MinimumPlotEstimateSamples = 30;
        private const string PlotKey = "VirtualGaze.OffsetPlot.V1";
        private readonly Queue<Point> plotOffsets = new Queue<Point>();
        private bool plotDirty;
        public Point[] PlotOffsets { get { return plotOffsets.ToArray(); } }
        private string priorPair = "";
        private string currentPair = "";
        private string pendingPair = "";
        private int newTargetEvidence;
        private int newCancellationEvidence;
        public VirtualGazeRecommendations()
        {
            for(int cell=0;cell<Cells;cell++) for(int k=0;k<4;k++)
            {
                var list = history[cell,k] = new List<Trial>();
                try
                {
                    object value;
                    if(!ApplicationData.Current.LocalSettings.Values.TryGetValue(Prefix+cell+"."+k,out value)) continue;
                    foreach(string row in Convert.ToString(value).Split(';'))
                    {
                        if(row.Length != 4+Sizes*2) continue;
                        var t = new Trial { Cell=cell, Type=(Kind)k, Limit=Decode(row,0)*50, MaxSize=Decode(row,2) };
                        if(t.Limit<250 || t.Limit>2000 || t.MaxSize<5 || t.MaxSize>80) continue;
                        bool valid=true;
                        for(int i=0;i<Sizes;i++) { t.Best[i]=Decode(row,4+i*2)*50; if(t.Best[i]<0 || t.Best[i]>2000) valid=false; }
                        if(valid) list.Add(t);
                    }
                    if(list.Count>Keep) list.RemoveRange(0,list.Count-Keep);
                }
                catch { }
            }
            try
            {
                var settings=ApplicationData.Current.LocalSettings.Values;
                object v;
                if(settings.TryGetValue(PlotKey,out v))
                {
                    foreach(string entry in Convert.ToString(v).Split(';'))
                    {
                        if(entry.Length != 4) continue;
                        int a=Decode(entry,0), b=Decode(entry,2);
                        if(a<0||a>1000||b<0||b>1000) continue;
                        plotOffsets.Enqueue(new Point((a-500)/10.0,(b-500)/10.0));
                        if(plotOffsets.Count>PlotLimit) plotOffsets.Dequeue();
                    }
                }
                if(settings.TryGetValue(Prefix+"pair",out v)) currentPair=Convert.ToString(v);
                if(settings.TryGetValue(Prefix+"pendingPair",out v)) pendingPair=Convert.ToString(v);
                if(settings.TryGetValue(Prefix+"newTargetEvidence",out v)) newTargetEvidence=Math.Max(0,Math.Min(35,Convert.ToInt32(v)));
                if(settings.TryGetValue(Prefix+"newCancellationEvidence",out v)) newCancellationEvidence=Math.Max(0,Math.Min(10,Convert.ToInt32(v)));
            } catch { }
        }
        private static string Encode(int n)
        {
            const string alphabet="0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            n=Math.Max(0,Math.Min(1295,n)); return new string(new[]{alphabet[n/36],alphabet[n%36]});
        }
        private static int Decode(string s,int i)
        {
            const string alphabet="0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            int a=alphabet.IndexOf(s[i]),b=alphabet.IndexOf(s[i+1]); return a<0||b<0?-1:a*36+b;
        }
        // One hold per interaction stream; reuses arrays across gaze samples.
        // Candidate sizes never exceed the actual visible control's short side.
        public void Observe(ref Hold hold, object key, Kind kind, Point center, double diameter,
            bool circular, double unitsPerMm, double width, double height, Point gaze,
            DateTimeOffset now, int limit, bool inside, Point? rawGaze = null)
        {
            if(width<=0||height<=0||unitsPerMm<=0||diameter<=0) { hold=null; return; }
            if(hold!=null && (hold.Key!=key || (now-hold.Last).TotalMilliseconds>300 ||
                Math.Abs(hold.Center.X-center.X)>1 || Math.Abs(hold.Center.Y-center.Y)>1 ||
                Math.Abs(hold.Scale-unitsPerMm)>.001)) hold=null;
            if(hold==null)
            {
                if(!inside) return;
                int max=Math.Min(80,(int)Math.Floor(diameter/unitsPerMm));
                if(max<5) return;
                int col=Math.Max(0,Math.Min(6,(int)(center.X/width*7)));
                int row=Math.Max(0,Math.Min(4,(int)(center.Y/height*5)));
                hold=new Hold { Key=key, Center=center, Scale=unitsPerMm, Started=now,
                    Data=new Trial { Cell=row*7+col, Type=kind, Limit=limit, MaxSize=max } };
            }
            hold.Last=now;
            // Sample actual raw gaze, not the filtered cursor. The first 200 ms
            // are excluded as acquisition; one sample every 100 ms avoids oversampling.
            if(kind==Kind.Target && inside && rawGaze.HasValue &&
                (now-hold.Started).TotalMilliseconds>=200 &&
                (hold.LastPlotSample==default(DateTimeOffset)||(now-hold.LastPlotSample).TotalMilliseconds>=100))
            {
                var raw=rawGaze.Value;
                double ox=(raw.X-center.X)/unitsPerMm, oy=(raw.Y-center.Y)/unitsPerMm;
                if(!double.IsNaN(ox)&&!double.IsNaN(oy)&&Math.Abs(ox)<=50&&Math.Abs(oy)<=50)
                {
                    hold.Plot.Add(new Point(Math.Round(ox*10)/10,Math.Round(oy*10)/10));
                    if(hold.Plot.Count>20) hold.Plot.RemoveAt(0);
                    hold.LastPlotSample=now;
                }
            }
            double dx=Math.Abs(gaze.X-center.X),dy=Math.Abs(gaze.Y-center.Y);
            double needed=2*(circular?Math.Sqrt(dx*dx+dy*dy):Math.Max(dx,dy))/unitsPerMm;
            for(int i=0;i<=hold.Data.MaxSize-5;i++)
            {
                if(!inside||needed>i+5) { hold.Starts[i]=default(DateTimeOffset); continue; }
                if(hold.Starts[i]==default(DateTimeOffset)) hold.Starts[i]=now;
                int elapsed=(int)Math.Min(limit,Math.Max(0,(now-hold.Starts[i]).TotalMilliseconds));
                if(elapsed>hold.Data.Best[i]) hold.Data.Best[i]=elapsed;
            }
        }
        public void Finish(ref Hold hold, DateTimeOffset now, bool eligible)
        {
            var h=hold; hold=null;
            if(!eligible||h==null||(now-h.Last).TotalMilliseconds>300 ||
                (now-h.Started).TotalMilliseconds<150) return;
            var t=h.Data;
            if(t.Type==Kind.Target && h.Plot.Count>0)
            {
                foreach(var offset in h.Plot)
                {
                    plotOffsets.Enqueue(offset);
                    if(plotOffsets.Count>PlotLimit) plotOffsets.Dequeue();
                }
                plotDirty=true;
            }
            // Quantize downward to 50 ms before saving so reload cannot alter rates.
            for(int i=0;i<Sizes;i++) t.Best[i]=t.Best[i]/50*50;
            var list=history[t.Cell,(int)t.Type]; list.Add(t);
            if(list.Count>Keep) list.RemoveAt(0);
            dirty[t.Cell,(int)t.Type]=true;
            if(t.Type==Kind.Target) newTargetEvidence=Math.Min(35,newTargetEvidence+1);
            if(t.Type==Kind.Cancel) newCancellationEvidence=Math.Min(10,newCancellationEvidence+1);
            if(++pending>=8) Flush();
        }
        public void Flush()
        {
            for(int c=0;c<Cells;c++) for(int k=0;k<4;k++)
            {
                if(!dirty[c,k]) continue;
                try
                {
                    ApplicationData.Current.LocalSettings.Values[Prefix+c+"."+k]=string.Join(";",history[c,k].Select(t=>
                        Encode(t.Limit/50)+Encode(t.MaxSize)+string.Concat(t.Best.Select(v=>Encode(v/50)))));
                    dirty[c,k]=false;
                }
                catch { }
            }
            if(plotDirty) try
            {
                ApplicationData.Current.LocalSettings.Values[PlotKey]=string.Join(";",plotOffsets.Select(p=>Encode((int)Math.Round(p.X*10)+500)+Encode((int)Math.Round(p.Y*10)+500)));
                plotDirty=false;
            } catch { }
            pending=0;
            SaveConfirmation();
        }
        private void SaveConfirmation()
        {
            try
            {
                var settings=ApplicationData.Current.LocalSettings.Values;
                settings[Prefix+"pendingPair"]=pendingPair;
                settings[Prefix+"newTargetEvidence"]=newTargetEvidence;
                settings[Prefix+"newCancellationEvidence"]=newCancellationEvidence;
            } catch { }
        }
        internal sealed class Result
        {
            public int Dwell=1500, Size, Coverage, N, CancellationN, MenuN, ReleaseN;
            // Display-only early size estimates never become a confirmed pair.
            public int PreliminarySize, PlotN;
            public double PlotDiameter95;
            public int PendingSize, PendingDwell;
            public bool PendingCandidate;
            public string WithheldReason="";
            public int DisplaySize { get { return HasPair ? Size : PreliminarySize; } }
            public double Overall, Interior, Edge, Corner, Accidental;
            public bool HasPair, CancellationVerified;
            public string Trend="";
            public string Confidence { get { return !HasPair ? (PendingCandidate ? "Provisional — confirming" : PreliminarySize>0 ? "Preliminary — gaze offsets only" : "Insufficient data") : !CancellationVerified ? "Low — provisional" : N>=210 && CancellationN>=40 ? "High" : "Moderate"; } }
            public string DwellText { get { return Dwell+" ms"+(HasPair&&CancellationVerified?"":" (provisional)"); } }
            public string SizeText { get { return HasPair ? Size+" mm (estimated)" : PreliminarySize>0 ? PreliminarySize+" mm (provisional)" : "NA — more practice needed"; } }
            public string Evidence { get { return HasPair ?
                string.Format("{0}/35 regions · {1} target attempts · {2:0}% overall · center {3:0}% / edge {4:0}% / corners {5:0}% · {6} cancellation trials",
                Coverage,N,Overall*100,Interior*100,Edge*100,Corner*100,CancellationN) :
                Coverage+"/35 regions with 3+ attempts · "+N+" target attempts · "+WithheldReason; } }
        }
        // Conservative minimums: equal regional coverage, pooled edge/corner
        // tolerance, and a per-cell floor once enough observations exist.
        // Menu and game data are retained separately; menu successes cannot
        // disguise weak controlled target trials or establish user intention.
        private static void RobustCounts(ref int n, ref int yes)
        {
            // Suppress a single contrary result only after at least seven
            // other comparable observations agree. Repeated failures or
            // successes remain evidence. Never delete the original record.
            if(n<8) return;
            if(yes==1) { n--; yes=0; }
            else if(n-yes==1) n--;
        }

        // Raw-offset fallback is a target-centered circular diameter containing
        // at least 95% of the retained measured points. It is not a dwell-tested
        // minimum and is not used to change settings or confirm a virtual pair.
        private Result InitialResult()
        {
            var result=new Result { PlotN=plotOffsets.Count };
            if(result.PlotN>=MinimumPlotEstimateSamples)
            {
                var radii=plotOffsets.Select(p=>Math.Sqrt(p.X*p.X+p.Y*p.Y)).OrderBy(r=>r).ToArray();
                int index=(int)Math.Ceiling(radii.Length*.95)-1;
                result.PlotDiameter95=2*radii[index];
                result.PreliminarySize=Math.Max(5,(int)Math.Ceiling(result.PlotDiameter95));
            }
            return result;
        }
        public Result Calculate()
        {
            var result=InitialResult();
            for(int c=0;c<Cells;c++)
            {
                if(history[c,0].Count>=3) result.Coverage++;
                result.N+=history[c,0].Count; result.MenuN+=history[c,1].Count; result.ReleaseN+=history[c,3].Count;
                result.CancellationN+=history[c,2].Count;
            }
            if(result.Coverage<35||result.N<105)
            {
                result.WithheldReason="regional validation requires 3+ attempts in all 35 regions";
                return result;
            }
            Result provisional=null, firstVerified=null, existing=null;
            // The feature recommends a minimum physical button size.
            // Within each cancellation-confidence tier, minimize size first,
            // then choose the shortest dwell that passes every guardrail.
            for(int size=5;size<=80;size++)
            for(int dwell=250;dwell<=2000;dwell+=50)
            {
                int n=0,yes=0,cancelN=0,cancelYes=0, menuN=0,menuYes=0,cover=0;
                int[] groupN=new int[3],groupYes=new int[3];
                bool cellOK=true;
                for(int c=0;c<Cells;c++)
                {
                    int cn=0,cy=0;
                    foreach(var t in history[c,0])
                    {
                        if(t.Limit<dwell||t.MaxSize<size) continue;
                        cn++; if(t.Best[size-5]>=dwell) cy++;
                    }
                    if(cn<3) { cellOK=false; break; }
                    RobustCounts(ref cn,ref cy);
                    if(cn>=5 && cy/(double)cn<.70) { cellOK=false; break; }
                    cover++; n+=cn; yes+=cy;
                    int row=c/7,col=c%7;
                    bool re=row==0||row==4,ce=col==0||col==6;
                    int g=re&&ce?2:re||ce?1:0; groupN[g]+=cn; groupYes[g]+=cy;
                    foreach(var t in history[c,2])
                    {
                        if(t.Limit<dwell||t.MaxSize<size) continue;
                        cancelN++; if(t.Best[size-5]>=dwell) cancelYes++;
                    }
                    foreach(var t in history[c,1])
                    {
                        if(t.Limit<dwell||t.MaxSize<size) continue;
                        menuN++; if(t.Best[size-5]>=dwell) menuYes++;
                    }
                }
                if(!cellOK||cover<35||n<105) continue;
                double all=yes/(double)n,center=groupYes[0]/(double)groupN[0],edge=groupYes[1]/(double)groupN[1],corner=groupYes[2]/(double)groupN[2];
                if(all<.95||center<.90||edge<.85||corner<.75) continue;
                RobustCounts(ref menuN,ref menuYes);
                if(menuN>=20&&menuYes/(double)menuN<.85) continue;
                double accidental=cancelN>0?cancelYes/(double)cancelN:0;
                if(cancelN>=10&&accidental>.05) continue;
                var candidate=new Result { HasPair=true, Dwell=dwell, Size=size, Coverage=cover,N=n,
                    Overall=all,Interior=center,Edge=edge,Corner=corner, CancellationN=cancelN,
                    Accidental=accidental,CancellationVerified=cancelN>=20,MenuN=result.MenuN,ReleaseN=result.ReleaseN,PlotN=result.PlotN,PlotDiameter95=result.PlotDiameter95 };
                if(dwell+"/"+size==currentPair) existing=candidate;
                if(candidate.CancellationVerified && firstVerified==null) firstVerified=candidate;
                if(provisional==null) provisional=candidate;
            }
            var preferred=firstVerified??provisional;
            if(preferred==null)
            {
                // Do not present a stale pair that has ceased to meet the
                // current safety criteria. Keep history for trend reporting.
                pendingPair=""; newTargetEvidence=newCancellationEvidence=0; SaveConfirmation();
                result.WithheldReason="no dwell/size pair meets all validation criteria";
                return result;
            }
            string pair=preferred.Dwell+"/"+preferred.Size;
            if(pair==currentPair)
            {
                pendingPair=""; newTargetEvidence=newCancellationEvidence=0; SaveConfirmation();
                return Track(preferred);
            }
            if(pair!=pendingPair)
            {
                pendingPair=pair; newTargetEvidence=newCancellationEvidence=0; SaveConfirmation();
            }
            // A new pair must survive additional evidence, not repeated
            // diagnostics refreshes. Cancellation-only evidence cannot
            // confirm a change in physical button size.
            if(newTargetEvidence>=35 && (firstVerified==null || newCancellationEvidence>=10))
            {
                pendingPair=""; newTargetEvidence=newCancellationEvidence=0; SaveConfirmation();
                return Track(preferred);
            }
            if(existing!=null)
            {
                var stable=Track(existing);
                stable.PendingSize=preferred.Size; stable.PendingDwell=preferred.Dwell;
                stable.Trend += " | candidate "+preferred.Size+" mm / "+preferred.Dwell+" ms awaiting confirmation ("+newTargetEvidence+"/35 targets"+
                    (firstVerified!=null?", "+newCancellationEvidence+"/10 cancellations":"")+")";
                return stable;
            }
            result.PreliminarySize=preferred.Size;
            result.PendingCandidate=true;
            result.PendingSize=preferred.Size; result.PendingDwell=preferred.Dwell;
            result.WithheldReason="candidate awaits confirmation: "+newTargetEvidence+"/35 additional targets"+
                (firstVerified!=null ? ", "+newCancellationEvidence+"/10 cancellation trials" : "");
            result.Trend="New estimate awaiting additional practice";
            return result;
        }
        private Result Track(Result result)
        {
            string pair=result.Dwell+"/"+result.Size;
            if(pair!=currentPair)
            {
                priorPair=currentPair; currentPair=pair;
                try { ApplicationData.Current.LocalSettings.Values[Prefix+"pair"]=currentPair;
                    ApplicationData.Current.LocalSettings.Values[Prefix+"priorPair"]=priorPair; } catch { }
            }
            if(string.IsNullOrEmpty(priorPair)) try { object v; if(ApplicationData.Current.LocalSettings.Values.TryGetValue(Prefix+"priorPair",out v)) priorPair=Convert.ToString(v); } catch { }
            result.Trend=string.IsNullOrEmpty(priorPair)?"First estimate":"Previous pair: "+priorPair.Replace("/"," ms / ")+" mm";
            return result;
        }
        public string Report()
        {
            var a=Calculate();
            return "GLOBAL VIRTUAL GAZE RECOMMENDATIONS\r\nSuggested dwell: "+a.DwellText+
                "\r\nSuggested minimum button size: "+a.SizeText+"\r\nConfidence: "+a.Confidence+" (heuristic, not clinical)\r\n"+a.Evidence+
                "\r\nMenu selections: "+a.MenuN+"; variable releases: "+a.ReleaseN+
                "\r\nGaze offsets retained: "+a.PlotN+" (individual samples, not target attempts)"+
                "\r\nRecent 95% target-centered gaze diameter: "+(a.PlotN>=MinimumPlotEstimateSamples?a.PlotDiameter95.ToString("0.0")+" mm":"NA")+
                "\r\nPending virtual pair: "+(a.PendingSize>0?a.PendingSize+" mm / "+a.PendingDwell+" ms":"none")+
                "\r\nSize basis: "+(a.HasPair?"validated virtual pair":a.PendingCandidate?"qualifying candidate pending confirmation":a.PreliminarySize>0?"95% of retained raw target-relative offsets; not dwell-tested":"not enough measured offsets")+ 
                "\r\nCancellation evidence: "+(a.HasPair&&a.CancellationN>0?(a.Accidental*100).ToString("0.0")+"% virtual activations":a.CancellationN+" recorded trials; rate not validated")+
                "\r\n"+a.Trend+"\r\nVirtual estimates only; actual settings are unchanged.\r\n";
        }
    }
}
