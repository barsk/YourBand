using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YourBand.Core.Band;
using YourBand.Core.Chart;
using YourBand.Core.Engine;
using YourBand.Core.Playback;
using YourBand.Core.Songs;
using YourBand.Runtime.Band;
using YourBand.Runtime.Engine;
using YourBand.Runtime.Songs;
using YourBand.Runtime.UI;
using YourBand.Runtime.Vr;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace YourBand.Runtime.Desktop
{
    /// <summary>The game's controls; keys and the footswitch (through the engine) both become these.</summary>
    public enum Command
    {
        PlayPause, Restart, Home, BarBack, BarOn, SectionBack, SectionOn, Faster, Slower,
        NextPattern, NextTab, PreviousTab, NextSong, NextStyle, BandView, Vr, ControlPanel, ToneWindow, Tracks, Help, Quit,
    }

    /// <summary>
    /// The desktop game: loads a song, arranges the band's parts and hands them to the audio engine, runs the
    /// transport from the keyboard and the footswitch, and shows the chart at the music's position every frame.
    /// Without the engine it keeps time on its own, silently (as in M1).
    /// </summary>
    /// <remarks>
    /// Command line: <c>-song &lt;file&gt;</c> plays that song, <c>-demo</c> the built-in demo song (otherwise the
    /// first song in songs-local, or the demo if there is none). <c>-shot &lt;folder&gt; -at &lt;positions&gt;</c>
    /// renders a screenshot at each position (in quarter notes, comma separated; "countin" for the count-in) with
    /// every panel shown, then quits. <c>-noengine</c> does not look for the audio engine. <c>-parts drums,bass</c>
    /// gives the band only those parts (for checking them one at a time); <c>-style Rock</c> starts in that band style.
    /// <c>-view band</c> starts in the band view (the 3D band behind the chart; V switches it); <c>-nopanels</c>
    /// hides the panels in screenshots, <c>-nochart</c> the whole screen; <c>-cam guitarist</c> (or another
    /// role, optionally <c>:left</c>, <c>:right</c>, <c>:hands</c>) frames one musician. <c>-vr</c> starts in VR
    /// mode (X switches it; see VrMode for <c>-noxr</c> and <c>-xrruntime</c>).
    /// Without a running engine the game starts one (<c>-engine &lt;file&gt;</c>: which; <c>-engineargs "..."</c>: more
    /// for its command line) and closes it when it closes.
    /// </remarks>
    [RequireComponent(typeof(UIDocument))]
    public sealed class DesktopApp : MonoBehaviour
    {
        public StyleSheet style;

        static readonly DesktopScreen.Panel[] PanelOrder =
            { DesktopScreen.Panel.Song, DesktopScreen.Panel.Chords, DesktopScreen.Panel.Strumming, DesktopScreen.Panel.Tab };

        DesktopScreen screen;
        SongChart chart;
        Arrangement arrangement;
        BandConnections connections = new BandConnections();  // which track each instrument plays (the song's band file)
        BandStyle bandStyle;
        readonly List<string> songs = new List<string>();  // null: the demo song
        int songIndex, pattern;

        LocalTransport local;
        EngineLink link;
        EngineClock clock;
        EngineTransport engine;
        bool engineConnected;  // as last reported on the main thread
        System.Diagnostics.Process startedEngine;  // the engine this game started, if it did
        bool startingEngine;   // started, not connected yet
        bool loading;          // the window is covered, and the keys ignored, until the engine has taken the song
        bool switching;        // the loading is of another song or style (its sounds): the ring shows only if it takes a moment
        const float SwitchGrace = 0.4f;  // seconds a switch waits before showing the ring
        bool noEngine;         // there is none to wait for: none found to start, or it did not start
        float loadingSince;
        const float LoadingTimeout = 90f;  // seconds: a plugin that takes longer than this does not keep the window shut
        bool engineReady;      // connected, and has this song
        ITransport transport;
        double? hold;      // screenshots: keep the music here
        double? resumeFrom;  // where playing again goes, when not where the music stopped
        bool countInNext = true;  // the next play starts somewhere new: count in
        BandStage band;           // the 3D band, once the band view has been shown
        bool bandView;            // the 3D band behind the chart (V)
        string closeUp;           // screenshots: one musician framed (-cam)
        bool guitarForShots;      // screenshots: the band guitarist plays (-guitarplays; there is no engine)
        VrMode vr;
        float vrToggledAt = -10;  // when VR mode was last switched with a key
        bool bandViewBeforeVr;    // the band view as it was on the desktop

        static double Now => Time.realtimeSinceStartupAsDouble;

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool SetWindowText(IntPtr window, string text);

        /// <summary>The game window's title with the version, "YourBand 1.0.0" (the player's own title is the product name).</summary>
        static void TitleWithVersion()
        {
            if (Application.isEditor || Application.platform != RuntimePlatform.WindowsPlayer)
                return;
            var me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            for (var window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "UnityWndClass", null); window != IntPtr.Zero;
                 window = FindWindowEx(IntPtr.Zero, window, "UnityWndClass", null))
            {
                GetWindowThreadProcessId(window, out var process);
                if (process == me)
                    SetWindowText(window, Application.productName + " " + Application.version);
            }
        }

        void Start()
        {
            TitleWithVersion();
            // smooth enough for the scrolling chart, and leaves the processor to the audio engine
            Application.targetFrameRate = 120;
            var root = GetComponent<UIDocument>().rootVisualElement;
            if (style != null)
                root.styleSheets.Add(style);
            screen = new DesktopScreen();
            root.Add(screen);
            screen.Strip.SeekToBar += bar => Seek(chart.Bars[Mathf.Clamp(bar, 0, chart.Bars.Count - 1)].AtQuarter);
            // a bar clicked in the tracks overlay: there, with that track's tab (a doubling track's is its twin's); the
            // overlay stays open until M
            screen.Tracks.BarChosen += (bar, track) =>
            {
                SeekBar(bar);
                screen.ShowTabOf(BandConnections.Played(chart.Song, track));
            };
            foreach (var panel in PanelOrder)
                screen.SetShown(panel, PlayerPrefs.GetInt("panel." + panel, 1) == 1);

            var args = Environment.GetCommandLineArgs();
            string Arg(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();
            songs.AddRange(SongLibrary.Files());
            songs.Add(null);
            var requested = Arg("-song");
            if (requested != null)
            {
                requestedSong = Path.GetFullPath(requested);
                songs.Insert(0, requestedSong);
                songIndex = 0;
            }
            else if (args.Contains("-demo"))
                songIndex = songs.Count - 1;
            // the song open last time, unless this run is told which song to show (-song, -demo) or is a test (-shot)
            rememberSong = requested == null && !args.Contains("-demo") && Arg("-shot") == null;
            if (rememberSong)
            {
                var last = PlayerPrefs.GetString(LastSongKey, "");
                var lastIndex = songs.FindIndex(s => s != null && string.Equals(Path.GetFileName(s), last, StringComparison.OrdinalIgnoreCase));
                if (lastIndex >= 0)
                    songIndex = lastIndex;
            }

            // screenshots are of the chart alone: the band stays out of it
            if (!args.Contains("-noengine") && Arg("-shot") == null)
            {
                link = new EngineLink();
                clock = new EngineClock();
                engine = new EngineTransport(link, clock);
                link.ConnectionChanged += OnEngineConnection;
                link.Message += OnEngineMessage;
                link.Start();
                StartCoroutine(StartEngineIfNeeded(Arg("-engine"), Arg("-engineargs") ?? ""));
                loading = true;  // until the band has its first song
                loadingSince = Time.realtimeSinceStartup;
            }
            vr = gameObject.AddComponent<VrMode>();
            vr.Commanded += Execute;
            Load(songIndex);
            // the band is on from the start where the band pack is installed, unless it was hidden (V) last time; -view chart
            // starts with the chart alone, as screenshots (-shot) do
            var view = Arg("-view");
            rememberBandView = view == null && Arg("-shot") == null;
            if (view == "band")
                SetBandView(true);
            else if (rememberBandView && PlayerPrefs.GetInt(BandViewKey, 1) == 1 && (Application.isEditor || File.Exists(BandStage.PackPath)))
                SetBandView(true, quiet: true);
            if (args.Contains("-vr"))
                SetVr(true);
            if (args.Contains("-nochart"))
                screen.style.display = DisplayStyle.None;
            closeUp = Arg("-cam");
            Musician.Logging = args.Contains("-bandlog");
            guitarForShots = args.Contains("-guitarplays");

            var shots = Arg("-shot");
            if (shots != null)
                StartCoroutine(Shots(shots, (Arg("-at") ?? "0").Split(',')));
        }

        void OnDestroy()
        {
            if (engineReady)
                engine.Pause();
            // an engine the game started goes with it (it also notices the game is gone, should this not arrive)
            if (startedEngine != null && engineConnected)
                link.Send(EngineProtocol.Quit());
            link?.Dispose();
            clock?.Dispose();
        }

        /// <summary>Starts the audio engine if there is none: give a running one a moment to answer first.</summary>
        IEnumerator StartEngineIfNeeded(string program, string extraArguments)
        {
            yield return new WaitForSecondsRealtime(1.0f);
            if (engineConnected || EngineProcess.IsRunning())
                yield break;
            startedEngine = EngineProcess.Start(EngineProcess.Find(program), extraArguments);
            startingEngine = startedEngine != null;
            noEngine = startedEngine == null;
        }

        string songPath;  // the song file being played (null: the demo)
        const string LastSongKey = "song.last";  // PlayerPrefs: the file name of the song open last, opened again at the next start
        const string BandViewKey = "view.band";  // PlayerPrefs: whether the 3D band is shown (V), as at the next start
        bool rememberBandView;  // whether V is remembered (not in a run told its view, or a test)
        bool rememberSong;  // whether opening a song is remembered (not in a run told its song, or a test)
        string requestedSong;  // the song file on the command line (-song), first in the list

        /// <summary>
        /// A song the control panel's import window has just written: the list is read again from songs-local and the song
        /// opened (even if it is the one open: it may be a new import of it). Only a song file in songs-local is taken.
        /// </summary>
        void OpenImported(string path)
        {
            var folder = SongLibrary.LocalFolder();
            string full = null;
            try
            {
                full = string.IsNullOrEmpty(path) ? null : Path.GetFullPath(path);
            }
            catch (Exception)
            {
            }
            if (folder == null || full == null || !full.EndsWith(".song.json", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            {
                Debug.LogWarning("YourBand: the control panel imported a song that is not in songs-local, not opening it: " + path);
                return;
            }
            ReadSongList();
            var index = songs.FindIndex(s => s != null && string.Equals(Path.GetFullPath(s), full, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                Load(index);
        }

        /// <summary>The song list again: the song on the command line, the files in songs-local, and the demo song (null) last.</summary>
        void ReadSongList()
        {
            songs.Clear();
            if (requestedSong != null)
                songs.Add(requestedSong);
            songs.AddRange(SongLibrary.Files());
            songs.Add(null);
        }

        /// <summary>
        /// A song the control panel asks to delete (after its confirmation): its song file and its band file go to the Recycle
        /// Bin, so it can be got back. Only a song file in songs-local, the one the list shows under that name, is deleted. The list
        /// is read again; the song after the deleted one opens if it was the open song (the demo song when none is left).
        /// </summary>
        void DeleteSong(int index, string name)
        {
            string full = null;
            try
            {
                full = index >= 0 && index < songs.Count && songs[index] != null ? Path.GetFullPath(songs[index]) : null;
            }
            catch (Exception)
            {
            }
            var folder = SongLibrary.LocalFolder();
            if (folder == null || full == null || !full.EndsWith(".song.json", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)
                || SongName(full) != name)
            {
                Debug.LogWarning($"YourBand: not deleting '{name}': it is not a song file in songs-local (or the list has changed)");
                if (engineConnected)
                    SendSongList();  // (the engine's list may be out of date)
                return;
            }
            var wasOpen = index == songIndex;
            var open = songPath;
            if (!RecycleBin.Move(full, BandConnections.PathFor(full)))
            {
                Debug.LogWarning($"YourBand: could not move '{name}' to the Recycle Bin");
                if (engineConnected)
                    SendSongList();
                return;
            }
            Debug.Log($"YourBand: deleted {name} (to the Recycle Bin)");
            if (requestedSong != null && string.Equals(Path.GetFullPath(requestedSong), full, StringComparison.OrdinalIgnoreCase))
                requestedSong = null;
            ReadSongList();
            if (wasOpen)
                Load(Math.Min(index, songs.Count - 1));  // (the one that came after it, or the demo song)
            else
            {
                songIndex = Math.Max(0, songs.FindIndex(s => s == null ? open == null : open != null && string.Equals(Path.GetFullPath(s), Path.GetFullPath(open), StringComparison.OrdinalIgnoreCase)));
                if (engineConnected)
                    SendSongList();
            }
        }

        void Load(int index)
        {
            songIndex = (index % songs.Count + songs.Count) % songs.Count;
            var path = songs[songIndex];
            songPath = path;  // before the band is arranged: the engine is told where the song is from
            Song song;
            var loadedFile = false;
            try
            {
                song = path == null ? DemoSong.Create() : SongJson.Load(path);
                loadedFile = path != null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"YourBand: could not load {path}, playing the demo song instead: {e.Message}");
                song = DemoSong.Create();
            }
            if (transport != null && transport.Playing)
                transport.Pause();
            chart = new SongChart(song);
            local = new LocalTransport(song.Tempo, () => Now);
            pattern = 0;
            countInNext = true;
            resumeFrom = null;
            screen.SetSong(chart);
            connections = LoadConnections(loadedFile ? path : null);
            var styleName = Environment.GetCommandLineArgs().SkipWhile(a => a != "-style").Skip(1).FirstOrDefault();
            Arrange(styleName != null ? BandStyle.Named(styleName) : Arranger.DefaultStyle(song));
            Debug.Log($"YourBand: {song.Info.Artist} - {song.Info.Title}, {chart.Bars.Count} bars ({path ?? "demo"})");
            if (rememberSong && loadedFile)
            {
                PlayerPrefs.SetString(LastSongKey, Path.GetFileName(path));
                PlayerPrefs.Save();
            }
            Debug.Log("YourBand: song from " + SongOrigin.Describe(song, path));
            if (engineConnected)
                SendSongList();
        }

        /// <summary>A song's track connections (its band file), none chosen for the demo or if the file cannot be read.</summary>
        static BandConnections LoadConnections(string songFile)
        {
            try
            {
                return BandConnections.Load(songFile);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"YourBand: could not read the band file of {songFile}, connecting the tracks automatically: {e.Message}");
                return new BandConnections();
            }
        }

        /// <summary>
        /// An instrument's track as chosen in the control panel (-1: its default part, <see cref="TrackRef.NoneIndex"/>:
        /// out of the band): kept in the song's band file, and the band arranged again (which gives the engine the new
        /// parts and the tracks).
        /// </summary>
        void Connect(string id, int trackIndex)
        {
            var instrument = BandConnections.InstrumentOf(id);
            if (instrument == null)
                return;
            var none = trackIndex == TrackRef.NoneIndex;
            var track = trackIndex < 0 ? null : chart.Song.Tracks.FirstOrDefault(t => t.Index == trackIndex);
            connections.Choose(instrument.Value, none ? TrackRef.None : TrackRef.Of(track));
            if (songPath != null)
                try
                {
                    connections.Save(songPath);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"YourBand: could not keep the choice in the band file of {songPath}: {e.Message}");
                }
            Debug.Log($"YourBand: {BandConnections.Names[instrument.Value]} plays " + (none ? "nothing: it is out of the band" : track != null ? $"the track {track.Name}" : "its default part"));
            Arrange(bandStyle);
        }

        /// <summary>A song file's name without its suffix: what the engine's song list shows ("heart-of-gold-gpx-ug").</summary>
        static string SongName(string path) =>
            path == null ? "Demo song" : Path.GetFileName(path).Replace(".song.json", "").Replace(".json", "");

        /// <summary>The engine's song list: the songs the game can open, and the one it has open.</summary>
        void SendSongList() => link.Send(EngineProtocol.Songs(songs.Select(SongName), songIndex));

        /// <summary>Which of the band plays each of the song's tracks, as the tracks overlay names them.</summary>
        Dictionary<SongTrack, string> Players()
        {
            var players = new Dictionary<SongTrack, string>();
            foreach (var (instrument, name) in new[]
                     {
                         (Instrument.RhythmGuitar, "rhythm guitar"), (Instrument.Bass, "bass"), (Instrument.Keys, "keys"),
                         (Instrument.Drums, "drums"), (Instrument.LeadGuitar, "lead guitar"), (Instrument.Instrument1, "instrument 1"),
                     })
                if (connections.TrackFor(chart.Song, instrument) is SongTrack track)
                    players[track] = players.TryGetValue(track, out var other) ? other + ", " + name : name;
            return players;
        }

        /// <summary>Writes the band's parts in a style and gives them to the engine (which stops playing).</summary>
        void Arrange(BandStyle style)
        {
            bandStyle = style;
            arrangement = Arranger.Arrange(chart, style, connections);
            var players = Players();
            screen.Tracks.SetPlayers(players);
            screen.SetPlayedTracks(players.Keys.Select(t => BandConnections.Played(chart.Song, t)));  // the TAB panel says of a track that nobody in the band plays it
            var parts = Environment.GetCommandLineArgs().SkipWhile(a => a != "-parts").Skip(1).FirstOrDefault();
            if (parts != null)
            {
                bool Kept(BandPart part) => parts.Split(',').Contains(part.ToString().ToLowerInvariant());
                arrangement.Notes.RemoveAll(n => !Kept(n.Part));
                arrangement.Wheel.RemoveAll(w => !Kept(w.Part));
                if (!Kept(BandPart.Guitar))
                {
                    // the guitarist's strumming and string-by-string playing too (its held chords, strokes and picks)
                    arrangement.Strokes.Clear();
                    arrangement.Picks.Clear();
                    arrangement.Voicings.Clear();
                    arrangement.SingleSpans.Clear();
                }
            }
            band?.SetSong(chart, arrangement);
            engineReady = false;
            transport = local;
            if (engineConnected)  // otherwise it goes when the engine connects
                SendSong();
        }

        void SendSong()
        {
            // the engine loads the song's sounds before it answers: the window waits for it as at the start
            if (!loading)
            {
                loading = true;
                switching = true;
                loadingSince = Time.realtimeSinceStartup;
            }
            // the tracks first: the engine puts an instrument playing a track on its sound for that, else on its playstyle's
            link.Send(EngineProtocol.Tracks(chart.Song, connections));
            SendStage(true);
            link.Send(EngineProtocol.Load(chart.Song.Info.Title, chart.Song.Tempo, arrangement, bandStyle.KeysSound,
                                          SongOrigin.Describe(chart.Song, songPath), SongName(songPath)));
            link.Send(EngineProtocol.Mix(BandPart.Keys, bandStyle.KeysGain));
        }

        /// <summary>
        /// The musicians' places on stage as the band instruments' pans (the leads have no musician: the middle), when they
        /// have moved since they were last sent (in VR you can move them), or always.
        /// </summary>
        void SendStage(bool always)
        {
            var pans = new Dictionary<string, double> { ["lead"] = 0, ["instrument1"] = 0 };
            foreach (var kv in BandStage.Pans(band))
                pans[kv.Key switch
                {
                    BandRole.Drummer => "drums",
                    BandRole.Bassist => "bass",
                    BandRole.Guitarist => "rhythm",
                    _ => "keys",
                }] = kv.Value;
            if (!always && sentStage != null && pans.All(kv => sentStage.TryGetValue(kv.Key, out var was) && Math.Abs(was - kv.Value) < 0.02))
                return;
            sentStage = pans;
            link.Send(EngineProtocol.Stage(pans));
        }

        Dictionary<string, double> sentStage;  // the pans the engine has
        float nextStageLook;  // when to look whether the musicians have moved

        /// <summary>
        /// While the audio engine starts: the window is covered with a circling ring and the keys are ignored (Esc still
        /// leaves), until the band has its first song. It also ends when there is no engine to wait for, when the engine
        /// the game started has exited, and after <see cref="LoadingTimeout"/>. The same while the engine loads another
        /// song's sounds (or another style's), the ring once that takes longer than <see cref="SwitchGrace"/>.
        /// </summary>
        void UpdateLoading()
        {
            if (!loading)
                return;
            string done = null;
            if (engineReady)
                done = "the band has the song";
            else if (noEngine)
                done = "no audio engine to wait for";
            else if (startedEngine != null && startedEngine.HasExited)
                done = "the audio engine exited";
            else if (Time.realtimeSinceStartup - loadingSince > LoadingTimeout)
                done = "the audio engine did not answer in time";
            if (done != null)
            {
                loading = false;
                screen.SetLoading(null);
                if (!switching || Time.realtimeSinceStartup - loadingSince > SwitchGrace)
                    Debug.Log($"YourBand: window open after {Time.realtimeSinceStartup - loadingSince:0.0} s ({done})");
                switching = false;
                return;
            }
            if (switching)
                screen.SetLoading(Time.realtimeSinceStartup - loadingSince > SwitchGrace ? "Loading the band's sounds for the song..." : null);
            else
                screen.SetLoading(engineConnected ? "Loading the song into the band..." : startingEngine ? "Starting the audio engine..." : "Waiting for the audio engine...");
        }

        void OnEngineConnection(bool connected)
        {
            Debug.Log("YourBand: audio engine " + (connected ? "connected" : "gone"));
            engineConnected = connected;
            startingEngine = false;
            if (connected)
            {
                local.Pause();
                SendSongList();
                SendSong();
            }
            else
            {
                // carry on silently from where the music was
                var at = engineReady ? Math.Max(0, engine.Quarter) : local.Quarter;
                engineReady = false;
                transport = local;
                local.Seek(at);
            }
        }

        void OnEngineMessage(string type, JObject message)
        {
            if (type == "loaded")
            {
                // the band has the song: from here the engine's clock is the music
                var at = Math.Max(0, transport.Quarter);
                var wasPlaying = transport.Playing;
                local.Pause();
                engineReady = true;
                transport = engine;
                engine.Refresh();
                if (wasPlaying)
                    engine.Play(at, 0);
                else
                    engine.Seek(at);
                if (Math.Abs(local.Speed - 1) > 1e-6)
                    engine.SetSpeed(local.Speed);
                Debug.Log($"YourBand: the band has {chart.Song.Info.Title} ({(int)message["notes"]} notes, keys {(string)message["keys"]})");
            }
            else if (type == "openSong")
            {
                // chosen in the engine's song list
                var index = (int?)message["index"] ?? -1;
                if (index >= 0 && index < songs.Count && index != songIndex)
                    Load(index);
            }
            else if (type == "importedSong")
                OpenImported((string)message["path"]);
            else if (type == "deleteSong")
                DeleteSong((int?)message["index"] ?? -1, (string)message["name"]);
            else if (type == "connect")
                Connect((string)message["instrument"], (int?)message["track"] ?? -1);
            else if (type == "style")
            {
                // a band playstyle chosen in the control panel
                var name = (string)message["name"];
                if (BandStyle.All.Any(s => s.Name == name) && name != bandStyle.Name)
                {
                    Debug.Log($"YourBand: the band plays {name} (chosen in the control panel)");
                    Arrange(BandStyle.Named(name));
                }
            }
            else if (type == "command" && Enum.TryParse((string)message["command"] switch
                     {
                         "playPause" => "PlayPause",
                         "restart" => "Restart",
                         "sectionPrevious" => "SectionBack",
                         "sectionNext" => "SectionOn",
                         _ => "",
                     }, out Command command))
                Execute(command);
        }

        void Update()
        {
            if (chart == null)
                return;
            link?.Poll();
            if (engineReady)
                engine.Refresh();
            if (engineConnected && Time.realtimeSinceStartup >= nextStageLook)
            {
                nextStageLook = Time.realtimeSinceStartup + 1f;
                SendStage(false);
            }
            UpdateLoading();
            HandleKeys();
            if (hold != null && !transport.Playing)
                transport.Play(hold.Value, 0);
            var quarter = hold ?? transport.Quarter;
            if (transport.Playing && quarter >= chart.EndQuarter && hold == null)
            {
                transport.Pause();
                transport.Seek(chart.EndQuarter - 1e-6);
            }
            var status = link == null ? "" : engineReady ? $"band: {bandStyle.Name}" : engineConnected ? "band: loading"
                : startingEngine ? "band: starting the engine" : "no band (engine not running)";
            if (vr.Active)
                status += (status == "" ? "" : "   ") + vr.Status;
            screen.Show(quarter, CountInAt(quarter), new TransportState(transport.Playing, transport.Speed, chart.Song.Tempo.SecondsAt(Math.Max(0, quarter)), status), pattern);
            if (bandView && band != null)
            {
                // the guitarist plays with the band (an engine there to hear it), unless the rhythm guitar is out of it
                band.GuitarPlays = (engineConnected && !connections.IsOut(Instrument.RhythmGuitar)) || guitarForShots;
                band.Show(quarter, chart.Song.Tempo.SecondsAt(Math.Max(0, quarter)));
                if (closeUp != null && Camera.main != null && !vr.Active)
                    band.Frame(Camera.main, closeUp);
            }
        }

        /// <summary>The 3D band behind the chart (the default where the band pack is installed), or the chart alone.</summary>
        /// <param name="quiet">No notice if the band cannot be shown (at the start: it is only the default).</param>
        void SetBandView(bool on, bool quiet = false)
        {
            if (on && band == null)
            {
                band = BandStage.Create(out var missing);
                if (band == null)
                {
                    Debug.LogWarning("YourBand: no band view: " + missing);
                    if (!quiet)
                        screen.Notice("No band view: the 3D band is an optional download (the band pack, with the release).");
                    return;
                }
                band.SetSong(chart, arrangement);
            }
            bandView = on;
            if (band != null)
                band.gameObject.SetActive(on);
            var eye = Camera.main;
            if (eye != null && !vr.Active)  // in VR the headset has the camera
            {
                eye.transform.position = on ? BandStage.ViewFrom : new Vector3(0, 1.6f, -4);
                eye.transform.rotation = on ? Quaternion.LookRotation(BandStage.ViewAt - BandStage.ViewFrom) : Quaternion.identity;
                eye.fieldOfView = 50;
            }
            Debug.Log("YourBand: " + (on ? "band view" : "chart view"));
        }

        /// <summary>
        /// V: the band shown or hidden, now and at the next start. Not in VR, where the band is shown for its own sake, nor
        /// when there is no band to show (the band pack may be installed later).
        /// </summary>
        void ToggleBandView()
        {
            var on = !bandView;
            SetBandView(on);
            if (!rememberBandView || vr.Active || bandView != on)
                return;
            PlayerPrefs.SetInt(BandViewKey, on ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>VR mode: the band in your room and the chart on a board, in the headset; or the desktop.</summary>
        void SetVr(bool on)
        {
            if (on == vr.Active)
                return;
            if (on)
            {
                bandViewBeforeVr = bandView;
                SetBandView(true);  // the band is what VR is for
                vr.Enter(band, GetComponent<UIDocument>());
            }
            else
            {
                vr.Leave();
                SetBandView(bandViewBeforeVr);
            }
            screen.SetVr(on);
        }

        CountIn? CountInAt(double quarter)
        {
            var until = hold == null ? transport.CountInUntil : countInShot;
            if (double.IsNaN(until) || quarter >= until)
                return null;
            var target = chart.BarOf(until) ?? chart.Bars[0];
            var signature = target.Signature;
            var into = Math.Max(0, quarter - (until - signature.QuartersPerBar));
            var beat = (int)Math.Min(signature.Numerator - 1, Math.Floor(into / (4.0 / signature.Denominator)));
            return new CountIn(beat, into / signature.QuartersPerBar, signature, target.Index);
        }

        // ------------------------------------------------------------ transport
        int CurrentBar()
        {
            var until = transport.CountInUntil;
            if (!double.IsNaN(until))
                return chart.BarOf(until)?.Index ?? 0;
            return chart.BarOf(Math.Max(0, transport.Quarter))?.Index ?? 0;
        }

        /// <summary>Plays from the start of a bar, after a bar of count-in.</summary>
        void PlayFrom(int bar)
        {
            var target = chart.Bars[Mathf.Clamp(bar, 0, chart.Bars.Count - 1)];
            Play(target.AtQuarter, target);
        }

        /// <summary>
        /// Plays again: after a pause it carries on from exactly where the music stopped; from a new place (moved
        /// there, or the start) it counts in first.
        /// </summary>
        void Resume()
        {
            var at = resumeFrom ?? transport.Quarter;
            var bar = at < 0 ? null : chart.BarOf(at);
            if (bar == null || at >= chart.EndQuarter - 1e-3)
                PlayFrom(0);
            else if (resumeFrom != null || countInNext)
                Play(at, bar);
            else
            {
                Debug.Log($"YourBand: play on from {Where(at)}");
                transport.Play(at, 0);
            }
        }

        void Play(double from, ChartBar bar)
        {
            resumeFrom = null;
            countInNext = false;
            Debug.Log($"YourBand: play from {Where(from)}, after a count-in of {bar.Signature.Numerator} beats");
            transport.Play(from, bar.Quarters);
        }

        void Pause()
        {
            var until = transport.CountInUntil;
            // paused during a count-in: playing again counts in to where it was going
            resumeFrom = double.IsNaN(until) ? (double?)null : until;
            transport.Pause();
            Debug.Log($"YourBand: pause at {Where(transport.Quarter)}");
        }

        void Seek(double quarter)
        {
            resumeFrom = null;
            countInNext = true;
            quarter = Math.Max(0, Math.Min(quarter, chart.EndQuarter - 1e-6));
            Debug.Log($"YourBand: go to {Where(quarter)}");
            transport.Seek(quarter);
        }

        /// <summary>A position as bar and beat, counted from 1 as the chart shows them.</summary>
        string Where(double quarter)
        {
            var bar = chart.BarOf(Math.Max(0, quarter));
            if (bar == null)
                return $"quarter {quarter:0.##}";
            var beat = (quarter - bar.AtQuarter) / (4.0 / bar.Signature.Denominator);
            return $"bar {bar.Index + 1} beat {Math.Floor(beat) + 1}" + (quarter < 0 ? " (count-in)" : "");
        }

        void SeekBar(int bar) => Seek(chart.Bars[Mathf.Clamp(bar, 0, chart.Bars.Count - 1)].AtQuarter);

        void StepSection(int direction)
        {
            var bar = CurrentBar();
            var index = chart.SectionIndexOf(bar);
            if (index < 0)
            {
                SeekBar(direction > 0 ? chart.Sections.FirstOrDefault().FirstBar : 0);
                return;
            }
            // back: to the start of this section, or the one before if already at its start
            if (direction < 0 && bar - chart.Sections[index].FirstBar > 0)
                SeekBar(chart.Sections[index].FirstBar);
            else
                SeekBar(chart.Sections[Mathf.Clamp(index + direction, 0, chart.Sections.Count - 1)].FirstBar);
        }

        void Execute(Command command)
        {
            if (loading && command != Command.Quit)
                return;  // (the window is shut until the engine is up; Esc still leaves)
            switch (command)
            {
                case Command.PlayPause:
                    if (transport.Playing)
                        Pause();
                    else
                        Resume();
                    break;
                case Command.Restart: PlayFrom(0); break;
                case Command.Home: SeekBar(0); break;
                case Command.BarBack: SeekBar(CurrentBar() - 1); break;
                case Command.BarOn: SeekBar(CurrentBar() + 1); break;
                case Command.SectionBack: StepSection(-1); break;
                case Command.SectionOn: StepSection(1); break;
                case Command.Faster:
                case Command.Slower:
                    var speed = Math.Round(transport.Speed * 20 + (command == Command.Faster ? 1 : -1)) / 20;
                    transport.SetSpeed(Math.Max(0.5, Math.Min(1.5, speed)));
                    break;
                case Command.NextPattern: ++pattern; break;
                case Command.NextSong: Load(songIndex + 1); break;
                case Command.NextStyle:
                    var i = BandStyle.All.ToList().IndexOf(bandStyle);
                    var playing = transport.Playing;
                    var at = transport.Quarter;
                    Arrange(BandStyle.All[(i + 1) % BandStyle.All.Count]);
                    local.Seek(Math.Max(0, at));
                    if (playing)
                        local.Play(Math.Max(0, at), 0);
                    break;
                case Command.ControlPanel:
                case Command.ToneWindow:
                    if (engineConnected)
                    {
                        EngineProcess.AllowToFront();
                        link.Send(EngineProtocol.ShowWindow(command == Command.ControlPanel ? "controlPanel" : "guitar"));
                    }
                    break;
                case Command.BandView: ToggleBandView(); break;
                case Command.Vr:
                    // starting XR makes the input system see the keyboard again, and a key still down counts as
                    // pressed once more: a second X within a few seconds is that, not the user
                    if (Time.realtimeSinceStartup - vrToggledAt < 3f)
                    {
                        Debug.Log("YourBand: VR switch ignored (too soon after the last)");
                        break;
                    }
                    vrToggledAt = Time.realtimeSinceStartup;
                    SetVr(!vr.Active);
                    break;
                case Command.NextTab:
                case Command.PreviousTab:
                    if (screen.StepTab(command == Command.NextTab ? 1 : -1) is string shownTab)
                        Debug.Log("YourBand: the TAB panel shows " + shownTab);
                    break;
                case Command.Tracks: screen.ToggleTracks(); break;
                case Command.Help: screen.ToggleHelp(); break;
                case Command.Quit:
                    // Esc first closes what is open over the chart
                    if (!screen.CloseOverlays())
                        Application.Quit();
                    break;
            }
        }

        void HandleKeys()
        {
            var k = Keyboard.current;
            if (k == null)
                return;
            (Key key, Command command)[] keys =
            {
                (Key.Space, Command.PlayPause), (Key.R, Command.Restart), (Key.Home, Command.Home),
                (Key.LeftArrow, Command.BarBack), (Key.RightArrow, Command.BarOn),
                (Key.PageUp, Command.SectionBack), (Key.PageDown, Command.SectionOn),
                (Key.UpArrow, Command.Faster), (Key.DownArrow, Command.Slower),
                (Key.P, Command.NextPattern), (Key.L, Command.NextSong), (Key.B, Command.NextStyle), (Key.V, Command.BandView), (Key.X, Command.Vr),
                (Key.C, Command.ControlPanel), (Key.T, Command.ToneWindow), (Key.M, Command.Tracks),
                (Key.H, Command.Help), (Key.Escape, Command.Quit),
            };
            foreach (var (key, command) in keys)
                if (k[key].wasPressedThisFrame)
                    Execute(command);
            if (k.tabKey.wasPressedThisFrame)
                Execute(k.shiftKey.isPressed ? Command.PreviousTab : Command.NextTab);
            if (loading)
                return;
            Key[] panelKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4 };
            for (int i = 0; i < panelKeys.Length; ++i)
                if (k[panelKeys[i]].wasPressedThisFrame || k[Key.Numpad1 + i].wasPressedThisFrame)
                {
                    var panel = PanelOrder[i];
                    screen.SetShown(panel, !screen.IsShown(panel));
                    PlayerPrefs.SetInt("panel." + panel, screen.IsShown(panel) ? 1 : 0);
                }
        }

        // ------------------------------------------------------------ screenshots
        double countInShot = double.NaN;

        IEnumerator Shots(string folder, string[] positions)
        {
            Directory.CreateDirectory(folder);
            var panels = !Environment.GetCommandLineArgs().Contains("-nopanels");
            foreach (var panel in PanelOrder)
                screen.SetShown(panel, panels);
            Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
            for (int i = 0; i < 10; ++i)
                yield return null;
            foreach (var position in positions)
            {
                if (position == "countin")
                {
                    countInShot = 0;
                    hold = -2.5;
                }
                else
                {
                    countInShot = double.NaN;
                    hold = double.Parse(position, System.Globalization.CultureInfo.InvariantCulture);
                }
                for (int i = 0; i < 6; ++i)
                    yield return null;  // layout settles (labels are placed once they know their size)
                yield return new WaitForEndOfFrame();
                var image = ScreenCapture.CaptureScreenshotAsTexture();
                var file = Path.Combine(folder, "desktop_" + position.Replace('.', '_') + ".png");
                File.WriteAllBytes(file, image.EncodeToPNG());
                Debug.Log($"YourBand: screenshot {file} ({image.width} x {image.height})");
                Destroy(image);
            }
            Application.Quit();
        }
    }
}
