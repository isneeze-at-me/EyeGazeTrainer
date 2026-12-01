// Shared reusable effect player: distinct button activation and practice success clips.
using System;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace EyeGazeApiViability
{
    internal sealed class ButtonSelectionSound
    {
        private readonly string asset;
        public ButtonSelectionSound(string asset = "ButtonSelect.mp3") { this.asset = asset; }
        private MediaPlayer player;
        private MediaSource source;
        // A single independent player is reused; speech playback is untouched.
        public void Prepare()
        {
            if (player != null) return;
            try
            {
                source = MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/" + asset));
                player = new MediaPlayer { AutoPlay = false, Volume = 1, IsMuted = false };
                player.Source = source;
            }
            catch { Dispose(); }
        }
        public void Play()
        {
            try
            {
                Prepare();
                if (player == null) return;
                player.Pause();
                player.PlaybackSession.Position = TimeSpan.Zero;
                player.Play();
            }
            catch { /* Audio must never prevent selection or safe exit. */ }
        }
        public void Stop()
        {
            try { if (player != null) { player.Pause(); player.PlaybackSession.Position = TimeSpan.Zero; } }
            catch { }
        }
        public void Dispose()
        {
            try { if (player != null) { player.Pause(); player.Source = null; player.Dispose(); } }
            catch { }
            player = null;
            try { source?.Dispose(); } catch { }
            source = null;
        }
    }
}
