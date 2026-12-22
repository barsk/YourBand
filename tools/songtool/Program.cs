// songtool: the game's core code from the command line.
//
//   songtool import-ug <chords-page.html> [--tabs <tabs-page.html>] -o <song.json>
//       Imports an Ultimate Guitar song from pages saved in the browser, prints the import report.
//   songtool show <song.json> [--bars a-b] [--chart [--track <name>]]
//       Prints the chart bar by bar: section, chords, lyrics, and the riffs' notes per bar.
//   songtool engine-messages <song.json> [--style Ballad|Rock|Pop] [-o <file.jsonl>]
//       The messages the game sends the audio engine when it opens the song (tracks, then load), one JSON object per line,
//       with the band as the song's .band.json connects it: for engine/tools/replay_session.py.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using YourBand.Core.Band;
using YourBand.Core.Chart;
using YourBand.Core.Engine;
using YourBand.Core.Import.UltimateGuitar;
using YourBand.Core.Songs;

namespace YourBand.SongTool
{
    static class Program
    {
        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            try
            {
                if (args.Length >= 2 && args[0] == "import-ug")
                    return ImportUg(args);
                if (args.Length >= 1 && args[0] == "import")
                    return ImportCommand.Run(args);
                if (args.Length >= 2 && args[0] == "import-gpx")
                    return ImportGpx(args);
                if (args.Length >= 2 && args[0] == "export-strum")
                    return ExportStrum(args);
                if (args.Length >= 2 && args[0] == "diag-strum")
                    return DiagStrum(args);
                if (args.Length >= 2 && args[0] == "show")
                    return Show(args);
                if (args.Length >= 2 && args[0] == "band-guitar")
                    return BandGuitar(args);
                if (args.Length >= 2 && args[0] == "gpx-info")
                    return args.Length >= 5 && args[2] == "--beats" ? GpxInfo.Beats(args[1], int.Parse(args[3]), args[4])
                        : args.Length >= 3 && args[2] == "--order" ? GpxInfo.Order(args[1]) : GpxInfo.Print(args[1]);
                if (args.Length >= 2 && args[0] == "band-midi")
                    return BandMidiFile(args);
                if (args.Length >= 2 && args[0] == "engine-messages")
                    return EngineMessages(args);
                Console.WriteLine("usage:\n  " + ImportCommand.Usage.Replace("\n", "\n  ") + "\n  songtool import-ug <chords.html> [--tabs <tabs.html>] [--chords-per-bar n|auto] -o <song.json>\n  songtool import-gpx <file.gpx> [--track n] [--strum <chords.html|strum.json>] [--strum-map \"Section=Pattern;…\"] -o <song.json>\n  songtool export-strum <chords.html> -o <strum.json>\n  songtool diag-strum <file.gpx> [--track n]\n  songtool show <song.json> [--bars a-b] [--chart [--track <name>]]\n  songtool band-midi <song.json> [--bars a-b] [--rhythm default|track] [-o <file.mid>]\n  songtool engine-messages <song.json> [--style Ballad|Rock|Pop] [-o <file.jsonl>]\n  songtool gpx-info <file.gpx> [--beats <track> <bars> | --order]");
                return 1;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("songtool: " + e.Message);
                return 2;
            }
        }

        static string Option(string[] args, string name) =>
            args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();

        static int DiagStrum(string[] args)
        {
            var input = args[1];
            var trackOption = Option(args, "--track");
            var track = int.TryParse(trackOption, out var n) ? n : -1;
            GpxImporter.DiagStrum(input, track);
            return 0;
        }

        static int ImportGpx(string[] args)
        {
            var input = args[1];
            var trackOption = Option(args, "--track");
            var track = int.TryParse(trackOption, out var n) ? n : -1;
            var strumOption = Option(args, "--strum");
            var strum = strumOption != null ? LoadStrumming(strumOption) : null;
            var strumMapOption = Option(args, "--strum-map");
            var strumMap = strumMapOption != null ? ParseStrumMap(strumMapOption) : null;
            if (strumMap != null && strum == null)
                Console.Error.WriteLine("songtool: --strum-map has no effect without --strum");
            var output = Option(args, "-o") ?? Path.ChangeExtension(input, ".song.json");
            var song = GpxImporter.Import(input, out var report, track, strum, strumMap);
            if (strum != null)  // the strumming override is a source of its own
                song.Sources.Add(new Source { Kind = "ultimate-guitar-strumming", Url = strumOption, Supplies = { "strumming" } });
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
            SongJson.Save(song, output);
            Console.WriteLine($"{song.Info.Artist} - {song.Info.Title} (key {song.Info.Key}, tuning {string.Join(" ", song.Info.Tuning)}, capo {song.Info.Capo})");
            foreach (var note in report.Notes)
                Console.WriteLine("  " + note);
            ImportCommand.RangeWarnings(song);
            Console.WriteLine("Saved " + Path.GetFullPath(output));
            return 0;
        }

        /// <summary>
        /// The explicit section→pattern pairs of <c>--strum-map</c>: <c>"Verse 1=Verse;Chorus 1=Chorus"</c>, where the
        /// section <c>*</c> stands for every section. Names match as written (case-insensitive); the file's section
        /// names and the page's pattern names are what the import report prints.
        /// </summary>
        static Dictionary<string, string> ParseStrumMap(string option)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in option.Split(';'))
            {
                var trimmed = pair.Trim();
                if (trimmed == "")
                    continue;
                var i = trimmed.IndexOf('=');
                if (i <= 0 || i == trimmed.Length - 1)
                    throw new FormatException($"--strum-map pair '{trimmed}' is not of the form Section=Pattern");
                map[trimmed.Substring(0, i).Trim()] = trimmed.Substring(i + 1).Trim();
            }
            return map;
        }

        /// <summary>
        /// The optional UG strumming for a Guitar Pro import: a saved chords page (its strumming is extracted in
        /// this process) or a strumming file written by <c>export-strum</c>.
        /// </summary>
        static List<StrumPattern> LoadStrumming(string path)
        {
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                return SongJson.Load(path).Strumming;
            var page = UgPage.Load(path);
            var patterns = UgImporter.StrumPatterns(page, out var unknown);
            if (unknown.Count > 0)
                Console.Error.WriteLine($"songtool: UG strumming has unknown codes (taken as rest): {string.Join(", ", unknown)}");
            return patterns;
        }

        static int ExportStrum(string[] args)
        {
            var input = args[1];
            var output = Option(args, "-o") ?? Path.ChangeExtension(input, ".strum.json");
            var page = UgPage.Load(input);
            var patterns = UgImporter.StrumPatterns(page, out var unknown);
            var song = new Song { Strumming = patterns };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
            SongJson.Save(song, output);
            Console.WriteLine($"{patterns.Count} strumming pattern(s) from {page.Artist} - {page.Title}");
            foreach (var p in patterns)
                Console.WriteLine($"  {p.Name} (subdivision {p.Subdivision}): {string.Join(" ", p.Strokes.Select(Symbol))}");
            if (unknown.Count > 0)
                Console.WriteLine($"  unknown codes (taken as rest): {string.Join(", ", unknown)}");
            Console.WriteLine("Saved " + Path.GetFullPath(output));
            return 0;
        }

        static int ImportUg(string[] args)
        {
            var chords = UgPage.Load(args[1]);
            var tabsPath = Option(args, "--tabs");
            var tabs = tabsPath != null ? UgPage.Load(tabsPath) : null;
            var output = Option(args, "-o") ?? Path.ChangeExtension(args[1], ".song.json");
            var perBarOption = Option(args, "--chords-per-bar");
            var perBar = perBarOption == "auto" ? 0 : int.TryParse(perBarOption, out var n) ? n : UgImporter.ChordsPerBarFromPage;
            var song = UgImporter.Import(chords, tabs, out var report, perBar);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
            SongJson.Save(song, output);
            Console.WriteLine($"{song.Info.Artist} - {song.Info.Title} (key {song.Info.Key}, tuning {string.Join(" ", song.Info.Tuning)}, capo {song.Info.Capo})");
            foreach (var note in report.Notes)
                Console.WriteLine("  " + note);
            ImportCommand.RangeWarnings(song);
            Console.WriteLine("Saved " + Path.GetFullPath(output));
            return 0;
        }

        /// <summary>The band guitarist's part for a song: its strokes, and the stretches of single-string notes the tab gives it.</summary>
        static int BandGuitar(string[] args)
        {
            var song = SongJson.Load(args[1]);
            var chart = new SongChart(song);
            var a = Arranger.Arrange(chart);
            Console.WriteLine($"{song.Info.Artist} - {song.Info.Title}: {a.Strokes.Count} strokes, {a.Voicings.Count} voicing notes, "
                              + $"{a.SingleSpans.Count} single-note stretches, {a.Notes.Count(n => n.Single)} single notes");
            foreach (var (from, to) in a.SingleSpans)
            {
                var bar = chart.BarOf(from);
                var notes = a.Notes.Where(n => n.Single && n.AtQuarter >= from - 1e-6 && n.AtQuarter < to).Select(n => n.Pitch);
                Console.WriteLine($"  bar {(bar?.Index ?? 0) + 1,3}  {from:0.##}-{to:0.##}  notes {string.Join(" ", notes)}");
            }
            return 0;
        }

        /// <summary>The band guitarist's part as the engine sends it to Shreddage, as a MIDI file for a DAW: band-midi song.json -o out.mid [--bars 1-8].</summary>
        /// <summary>The tracks and load messages the game sends the engine for a song, as the game arranges it (the band as its band file connects it).</summary>
        static int EngineMessages(string[] args)
        {
            var path = args[1];
            var song = SongJson.Load(path);
            var chart = new SongChart(song);
            var connections = BandConnections.Load(path);
            var style = Option(args, "--style") is string name ? BandStyle.Named(name) : Arranger.DefaultStyle(song);
            var arrangement = Arranger.Arrange(chart, style, connections);
            var fileName = Path.GetFileName(path).Replace(".song.json", "").Replace(".json", "");
            var lines = new[]
            {
                EngineProtocol.Tracks(song, connections),
                EngineProtocol.Load(song.Info.Title, song.Tempo, arrangement, style.KeysSound, SongOrigin.Describe(song, path), fileName),
            };
            var output = Option(args, "-o") ?? Path.ChangeExtension(path, ".messages.jsonl");
            File.WriteAllLines(output, lines);
            Console.WriteLine($"Saved {Path.GetFullPath(output)}: the {style.Name} band for '{song.Info.Title}' ({arrangement.Notes.Count} notes, {arrangement.Voicings.Count} voicing notes, {arrangement.Strokes.Count} strokes, {arrangement.Picks.Count} picks)");
            return 0;
        }

        static int BandMidiFile(string[] args)
        {
            var song = SongJson.Load(args[1]);
            var chart = new SongChart(song);
            var output = Option(args, "-o") ?? Path.ChangeExtension(args[1], ".guitar.mid");
            double from = 0, to = chart.EndQuarter;
            var range = Option(args, "--bars");
            if (range != null)
            {
                var parts = range.Split('-');
                var first = int.Parse(parts[0]);
                var last = parts.Length > 1 ? int.Parse(parts[1]) : first;
                from = chart.Bars[Math.Max(0, first - 1)].AtQuarter;
                var end = chart.Bars[Math.Min(chart.Bars.Count, last) - 1];
                to = end.AtQuarter + end.Quarters;
            }
            // --rhythm default (the part the guitarist makes up) or track (the song's rhythm track)
            var rhythm = Option(args, "--rhythm") ?? "default";
            BandConnections connections = null;
            if (rhythm != "default")
            {
                connections = new BandConnections();
                var track = BandConnections.AutoConnect(song).TryGetValue(Instrument.RhythmGuitar, out var auto) ? auto
                          : song.Tracks.FirstOrDefault(t => song.Riffs.Any(r => r.Name == t.Name));
                if (track == null)
                {
                    Console.WriteLine("The song has no rhythm guitar track: --rhythm " + rhythm + " needs a Guitar Pro song.");
                    return 1;
                }
                connections.Choose(Instrument.RhythmGuitar, TrackRef.Of(track));
            }
            BandMidi.Write(song, output, from, to, connections);
            Console.WriteLine($"Saved {Path.GetFullPath(output)} (quarters {from:0.##}-{to:0.##}, {song.Tempo.BpmAt(from):0.#} BPM, channel 3, rhythm {rhythm})");
            return 0;
        }

        static int Show(string[] args)
        {
            var song = SongJson.Load(args[1]);
            var range = Option(args, "--bars");
            // --chart: the chords the chart shows (for the song's own track, or --track's), not the ones the band plays from
            var shownTrack = Option(args, "--track");
            var chart = shownTrack != null || args.Contains("--chart") ? new SongChart(song) : null;
            if (shownTrack != null)
                chart.ShowChordsOf(shownTrack);
            var bars = (chart ?? new SongChart(song)).Bars.Count;  // (as the game counts them: to the last note of any track)
            int first = 0, last = bars - 1;
            if (range != null)
            {
                var parts = range.Split('-');
                first = Math.Max(0, int.Parse(parts[0]) - 1);
                last = Math.Min(bars - 1, int.Parse(parts[parts.Length - 1]) - 1);
            }
            Console.WriteLine($"{song.Info.Artist} - {song.Info.Title}: {bars} bars, {string.Join(", ", song.Tempo.Tempos.Select(t => t.AtQuarter <= 0 ? $"{t.Bpm} BPM" : $"{t.Bpm} BPM from bar {song.Tempo.BarAt(t.AtQuarter).bar + 1}"))}, "
                              + $"strumming {string.Join(" ", song.Strumming.FirstOrDefault()?.Strokes.Select(Symbol) ?? new string[0])}");
            foreach (var t in song.Tracks)
                Console.WriteLine($"  track {t.Index}: {t.Name} (" + (t.SameAs != null ? $"same as {t.SameAs}"
                                  : $"{t.Kind}, {t.Notes.Count} notes" + (t.Tuning.Count > 0 ? $", tab in {string.Join(" ", t.Tuning)}" : "")) + ")");
            if (song.Tracks.Count > 0)
                Console.WriteLine("  connected automatically: " + string.Join(", ", BandConnections.AutoConnect(song).OrderBy(kv => kv.Key)
                                                                                         .Select(kv => $"{BandConnections.Names[kv.Key]} = {kv.Value.Name}")));
            string previousSection = null;
            for (int b = first; b <= last; ++b)
            {
                var start = song.Tempo.QuarterOfBar(b);
                var length = song.Tempo.SignatureAtBar(b).QuartersPerBar;
                var section = song.SectionAt(start)?.Name ?? "";
                if (section != previousSection)
                    Console.WriteLine($"[{section}]");
                previousSection = section;
                var inBar = chart != null ? chart.Bars[b].ShownChords.Select(c => c.Chord) : song.ChordsInBar(b);
                var chords = string.Join(" ", inBar.Select(c => c.AtQuarter < start ? "(" + c.Name + ")" : $"{c.Name}@{c.AtQuarter - start:0.#}"));
                var words = song.Lyrics.SelectMany(l => l.Words).Where(w => w.AtQuarter >= start && w.AtQuarter < start + length).Select(w => w.Text);
                var notes = song.Riffs.SelectMany(r => r.Notes).Count(n => n.AtQuarter >= start && n.AtQuarter < start + length);
                Console.WriteLine($"  {b + 1,4} {Clock(song.Tempo.SecondsAt(start)),6}  {chords,-22} {string.Join(" ", words)}{(notes > 0 ? $"   [{notes} riff notes]" : "")}");
            }
            if (song.Alternatives.Count > 0)
                Console.WriteLine($"{song.Alternatives.Count} stretches where the tabs page has other chords.");
            return 0;
        }

        static string Symbol(Stroke s) => s switch
        {
            Stroke.Down => "D", Stroke.Up => "U", Stroke.MutedDown => "d", Stroke.MutedUp => "u", Stroke.AccentDown => "D>", Stroke.AccentUp => "U>", _ => "-",
        };

        static string Clock(double seconds)
        {
            var s = (int)Math.Round(seconds);
            return $"{s / 60}:{s % 60:00}";
        }
    }
}
