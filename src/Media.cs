using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace FusionDesk
{
    /// <summary>Immutable snapshot of what is playing now.</summary>
    class MediaSnapshot
    {
        public string Title, Artist;
        public bool Playing;
        public Bitmap Art;
        public double PosSec, DurSec;
        public DateTime Stamp;

        public double CurrentPos()
        {
            double p = PosSec;
            if (Playing) p += (DateTime.Now - Stamp).TotalSeconds;
            return DurSec > 0 ? Math.Max(0, Math.Min(DurSec, p)) : 0;
        }
    }

    /// <summary>Reads the Windows media session (Spotify, browsers, players) on a background thread.</summary>
    class MediaService
    {
        public volatile MediaSnapshot Current;
        readonly ConcurrentQueue<string> commands = new ConcurrentQueue<string>();
        volatile bool stop;

        public void Start()
        {
            var t = new Thread(Loop) { IsBackground = true, Name = "Media" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        public void Stop() { stop = true; }

        public void Command(string c) { commands.Enqueue(c); }

        static T Await<T>(IAsyncOperation<T> op)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (op.Status == AsyncStatus.Started)
            {
                if (DateTime.UtcNow > until) { op.Cancel(); throw new TimeoutException(); }
                Thread.Sleep(5);
            }
            if (op.Status != AsyncStatus.Completed) throw new InvalidOperationException("WinRT op failed");
            return op.GetResults();
        }

        void Loop()
        {
            GlobalSystemMediaTransportControlsSessionManager mgr = null;
            string artKey = null; Bitmap art = null; int artTries = 0;
            DateTime nextPoll = DateTime.MinValue;

            while (!stop)
            {
                try
                {
                    if (mgr == null) mgr = Await(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());

                    string c; bool acted = false;
                    while (commands.TryDequeue(out c))
                    {
                        var s = mgr.GetCurrentSession();
                        if (s == null) continue;
                        if (c == "toggle") Await(s.TryTogglePlayPauseAsync());
                        else if (c == "next") Await(s.TrySkipNextAsync());
                        else if (c == "prev") Await(s.TrySkipPreviousAsync());
                        acted = true;
                    }
                    if (acted) nextPoll = DateTime.Now.AddMilliseconds(250);

                    if (DateTime.Now >= nextPoll)
                    {
                        nextPoll = DateTime.Now.AddSeconds(1);
                        var s = mgr.GetCurrentSession();
                        if (s == null) { Current = null; }
                        else
                        {
                            var props = Await(s.TryGetMediaPropertiesAsync());
                            var pb = s.GetPlaybackInfo();
                            var tl = s.GetTimelineProperties();
                            var snap = new MediaSnapshot();
                            snap.Title = props.Title ?? "";
                            snap.Artist = string.IsNullOrEmpty(props.Artist) ? (props.AlbumArtist ?? "") : props.Artist;
                            snap.Playing = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                            snap.PosSec = tl.Position.TotalSeconds;
                            snap.DurSec = (tl.EndTime - tl.StartTime).TotalSeconds;
                            snap.Stamp = tl.LastUpdatedTime.Year > 2000 ? tl.LastUpdatedTime.LocalDateTime : DateTime.Now;

                            string key = snap.Title + "|" + snap.Artist;
                            if (key != artKey) { artKey = key; art = null; artTries = 0; }
                            if (art == null && artTries < 5 && props.Thumbnail != null)
                            {
                                artTries++;
                                art = LoadArt(props.Thumbnail);
                            }
                            snap.Art = art;
                            Current = snap;
                        }
                    }
                }
                catch (Exception)
                {
                    Current = null;
                    mgr = null;
                    Thread.Sleep(2000);
                }
                Thread.Sleep(100);
            }
        }

        static Bitmap LoadArt(IRandomAccessStreamReference thumb)
        {
            try
            {
                using (var stream = Await(thumb.OpenReadAsync()))
                {
                    uint size = (uint)stream.Size;
                    if (size == 0) return null;
                    using (var reader = new DataReader(stream))
                    {
                        Await(reader.LoadAsync(size));
                        var bytes = new byte[size];
                        reader.ReadBytes(bytes);
                        using (var ms = new MemoryStream(bytes))
                        using (var img = Image.FromStream(ms))
                            return new Bitmap(img);
                    }
                }
            }
            catch { return null; }
        }    }
}
