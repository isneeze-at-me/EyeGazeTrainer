using System;
using Windows.Storage;

namespace EyeGazeApiViability
{
    // Aggregate-only local session data. Never stores coordinates or mouse trials.
    internal sealed class LevelTwoDiagnostics
    {
        private const string Prefix = "LevelTwo.Dwell.V1.";
        // Metric 1 changed definition. Preserve old data without mixing it
        // with acquisition-to-stability observations.
        private const string AcquisitionPrefix = "LevelTwo.Dwell.Acquisition.V4.";
        private static string Key(string kind,int metric)
        { return (metric==1 ? AcquisitionPrefix : Prefix)+kind+metric; }
        private readonly double[] numerator = new double[6], denominator = new double[6];
        public void Begin() { Array.Clear(numerator, 0, 6); Array.Clear(denominator, 0, 6); }
        public void Add(int metric, double n, double d) { numerator[metric] += n; denominator[metric] += d; }
        private double Read(string key, double fallback = -1)
        {
            try { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out v) && v is double ? (double)v : fallback; }
            catch { return fallback; }
        }
        public void Complete()
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                for (int i = 0; i < 6; i++)
                {
                    if (denominator[i] <= 0) continue;
                    double old = Read(Key("latest",i));
                    values[Key("previous",i)] = old;
                    values[Key("latest",i)] = numerator[i] / denominator[i];
                    values[Key("count",i)] = denominator[i];
                }
            }
            catch { }
        }
        public string Latest(int i)
        {
            double v = Read(Key("latest",i));
            return v < 0 ? "NA" : i == 1 ? v.ToString("0") + " ms" : (100 * v).ToString("0.0") + "%";
        }
        public string Summary(int i)
        {
            double v = Read(Key("latest",i)), old = Read(Key("previous",i));
            if (v < 0) return "NOT YET RECORDED";
            string trend = old < 0 ? "First session" : Math.Abs(v - old) < (i == 1 ? 50 : .01) ? "Stable" :
                ((i == 1 || i == 2 || i == 5) ? v < old : v > old) ? "Improved" : "Declined";
            return trend + " · " + Read(Key("count",i), 0).ToString("0") + " observations";
        }
        public int Best { get { return (int)Read(Prefix+"best", 0); } }
        public void SaveBest(int score)
        {
            try { if (score > Best) ApplicationData.Current.LocalSettings.Values[Prefix + "best"] = (double)score; } catch { }
        }
    }
}
