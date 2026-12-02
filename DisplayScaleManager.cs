// ============================================================================
// EyeGazeTrainer
// File: DisplayScaleManager.cs
// Purpose: Converts between UWP view units and estimated physical millimeters using a saved display reference.
// ============================================================================

using System;
using Windows.Graphics.Display;
using Windows.Storage;

namespace EyeGazeApiViability
{
    /// <summary>
    /// Shared physical-size conversion, with an optional 56 mm PCEye 5
    /// middle-camera-area reference, as specified for this project.
    /// No ruler or Tobii calibration APIs are used.
    /// </summary>
    internal sealed class DisplayScaleManager
    {
        public const double ReferenceWidthMillimeters = 56.0;
        private const double FallbackViewDpi = 96.0;
        public const double LevelOneDiameterMillimeters = 55.0;
        public const double BullseyeDiameterMillimeters = 3.5;
        // Old adjustments used an 85 mm reference and cannot be assumed correct.
        // Start from Windows DPI until the user aligns the new 56 mm bar.
        private const string SettingPrefix = "DisplaySizeAdjustment.V2.";
        private const double MinimumViewUnitsPerMillimeter = 0.05;
        private const double MaximumViewUnitsPerMillimeter = 30.0;

        private readonly string displayKey;
        private double viewUnitsPerMillimeter;
        private readonly double windowsViewUnitsPerMillimeter;

        public double ViewUnitsPerMillimeter { get { return viewUnitsPerMillimeter; } }
        public double ReferenceBarViewWidth { get { return ReferenceWidthMillimeters * viewUnitsPerMillimeter; } }
        public bool HasSavedAdjustment { get; private set; }

        // Initialize the per-display reference and recover a valid saved calibration.
        public DisplayScaleManager()
        {
            DisplayInformation display = DisplayInformation.GetForCurrentView();
            double pixelsPerView = Math.Max(1.0, display.RawPixelsPerViewPixel);
            double rawDpi = display.RawDpiX;
            // Raw DPI is physical pixels per inch; UWP layout uses view units.
            // Fall back to nominal 96 view DPI when Windows cannot report raw DPI.
            double automatic = rawDpi > 0 && !double.IsInfinity(rawDpi)
                ? rawDpi / pixelsPerView / 25.4 : FallbackViewDpi / 25.4;
            windowsViewUnitsPerMillimeter = IsValid(automatic)
                ? automatic : FallbackViewDpi / 25.4;
            viewUnitsPerMillimeter = windowsViewUnitsPerMillimeter;

            // UWP does not expose a reliable cross-session monitor hardware ID.
            // Approximate a per-display key using pixel dimensions, DPI and scale.
            // Two identical displays can share this setting.
            displayKey = SettingPrefix +
                display.ScreenWidthInRawPixels + "x" +
                display.ScreenHeightInRawPixels + "_" +
                Math.Round(rawDpi) + "_" + Math.Round(pixelsPerView * 100);
            try
            {
                object saved;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue(displayKey, out saved))
                {
                    double value = Convert.ToDouble(saved);
                    if (IsValid(value))
                    {
                        viewUnitsPerMillimeter = value;
                        HasSavedAdjustment = true;
                    }
                }
            }
            catch (Exception) { /* No storage issue should prevent eye-gaze usage. */ }
        }

        // Convert a physical length to UWP layout units.
        public double ToViewUnits(double millimeters)
        {
            return millimeters * viewUnitsPerMillimeter;
        }

        // Inverse of ToViewUnits: convert measured on-screen distances to physical mm.
        // Convert a measured layout distance to estimated millimeters.
        public double ToMillimeters(double viewUnits)
        {
            return viewUnits / viewUnitsPerMillimeter;
        }

        // Derive the conversion factor from the displayed reference width.
        public static double GetViewUnitsPerMillimeter(double referenceViewWidth)
        {
            return referenceViewWidth / ReferenceWidthMillimeters;
        }

        // Persist the selected physical-reference width for this display.
        public void SaveReferenceWidth(double displayedWidth)
        {
            double units = GetViewUnitsPerMillimeter(displayedWidth);
            if (!IsValid(units)) throw new ArgumentOutOfRangeException(nameof(displayedWidth));
            ApplicationData.Current.LocalSettings.Values[displayKey] = units;
            viewUnitsPerMillimeter = units;
            HasSavedAdjustment = true;
        }

        // Remove the persisted override before switching to Windows DPI.
        public void ResetToWindowsDpi()
        {
            ApplicationData.Current.LocalSettings.Values.Remove(displayKey);
            viewUnitsPerMillimeter = windowsViewUnitsPerMillimeter;
            HasSavedAdjustment = false;
        }

        // Validate numeric reference values before using them.
        private static bool IsValid(double value)
        {
            return value >= MinimumViewUnitsPerMillimeter &&
                   value <= MaximumViewUnitsPerMillimeter &&
                   !double.IsNaN(value) && !double.IsInfinity(value);
        }

        // Bound the requested reference dimension to the supported range.
        private static double Clamp(double value, double min, double max)
        {
            return Math.Max(min, Math.Min(max, value));
        }
    }
}
