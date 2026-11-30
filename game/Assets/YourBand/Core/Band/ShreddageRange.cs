using System.Collections.Generic;
using System.Linq;
using YourBand.Core.Songs;

namespace YourBand.Core.Band
{
    /// <summary>
    /// What of a song the band guitar's plugin, Shreddage 3 Stratus FREE in Kontakt, cannot play as written, for the
    /// import's warning. It is a guitar in standard tuning: its notes go from D#2 to E5 (<see cref="GuitarVoicing.Lowest"/>,
    /// <see cref="GuitarVoicing.Highest"/>; above E5 its keys are keyswitches), and a chord it strums must be fingered a
    /// note to a string up to the 12th fret. So a song in a lower tuning (drop D's low D2) or with notes above E5 is played
    /// with those notes moved an octave (the engine, for the band guitar and a lead on Kontakt: up from below D#2, down from
    /// above E5), and a chord that cannot be fingered has as few notes moved an octave as makes it so
    /// (<see cref="GuitarVoicing.Voice"/>). That changes the music: the warning says where and how much.
    /// </summary>
    public static class ShreddageRange
    {
        /// <summary>A part's notes outside the plugin's range, and its chords it cannot finger as written.</summary>
        public sealed class PartReport
        {
            public string Name = "";
            public int Below, Above, Chords;
            public bool Any => Below + Above + Chords > 0;
        }

        /// <summary>
        /// The song's guitar parts as the band guitar would play them: each guitar track of the file (a doubling one
        /// once), else (an Ultimate Guitar song) its tab and its strummed chords on the song's strings.
        /// </summary>
        public static List<PartReport> Check(Song song)
        {
            var parts = new List<(string Name, List<(double At, int Pitch)> Notes)>();
            foreach (var t in song.Tracks.Where(t => t.Kind == "guitar" && t.SameAs == null))
                parts.Add(($"{t.Name} (track {t.Index + 1})", t.Notes.Where(n => !n.Technique.Contains('x')).Select(n => (n.AtQuarter, n.Pitch)).ToList()));
            if (parts.Count == 0)
            {
                var open = Arranger.OpenStrings(song.Info);
                foreach (var riff in song.Riffs)
                    parts.Add((string.IsNullOrEmpty(riff.Name) ? "the tab" : riff.Name, riff.Notes
                        .Where(n => n.StringIndex >= 0 && n.StringIndex < open.Length && n.Fret >= 0 && !n.Technique.Contains('x'))
                        .Select(n => (n.AtQuarter, open[n.StringIndex] + n.Fret)).ToList()));
                var shapes = song.Voicings.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First());
                var strummed = new List<(double, int)>();
                foreach (var c in song.Chords)
                    if (c.Voicing != null && shapes.TryGetValue(c.Voicing, out var v))
                        for (int s = 0; s < v.Frets.Count && s < open.Length; ++s)
                            if (v.Frets[s] >= 0)
                                strummed.Add((c.AtQuarter, open[s] + v.Frets[s]));
                parts.Add(("the strummed chords", strummed));
            }

            var reports = new List<PartReport>();
            foreach (var (name, notes) in parts)
            {
                var report = new PartReport
                {
                    Name = name,
                    Below = notes.Count(n => n.Pitch < GuitarVoicing.Lowest),
                    Above = notes.Count(n => n.Pitch > GuitarVoicing.Highest),
                };
                // a chord: three or more notes struck together (a double stop is a lead's, and any two notes can be fingered)
                foreach (var together in notes.GroupBy(n => System.Math.Round(n.At, 3)))
                {
                    var pitches = together.Select(n => GuitarVoicing.Fold(n.Pitch)).Distinct().ToList();
                    if (pitches.Count >= 3 && !GuitarVoicing.CanVoice(pitches))
                        ++report.Chords;
                }
                if (report.Any)
                    reports.Add(report);
            }
            return reports;
        }

        /// <summary>The import's warning, one line each (none when the song is all in range): what is moved, and why.</summary>
        public static List<string> Warnings(Song song)
        {
            var parts = Check(song);
            var lines = new List<string>();
            if (parts.Count == 0)
                return lines;
            lines.Add("Shreddage 3 Stratus FREE (the guitar plugin in Kontakt) is a guitar in standard tuning: it plays from D#2 to E5, "
                      + "and chords up to the 12th fret. This song goes outside that, so on it some notes play an octave away from "
                      + "where they are written:");
            var open = Arranger.OpenStrings(song.Info);
            if (open.Min() < GuitarVoicing.Lowest)
                lines.Add($"  the song is tuned {string.Join(" ", song.Info.Tuning)}" + (song.Info.Capo > 0 ? $" (capo {song.Info.Capo})" : "")
                          + ", lower than standard (drop D or lower): its lowest notes play an octave higher");
            foreach (var p in parts)
            {
                var what = new List<string>();
                if (p.Below > 0)
                    what.Add(p.Below == 1 ? "1 note below D#2 plays an octave higher" : $"{p.Below} notes below D#2 play an octave higher");
                if (p.Above > 0)
                    what.Add(p.Above == 1 ? "1 note above E5 plays an octave lower" : $"{p.Above} notes above E5 play an octave lower");
                if (p.Chords > 0)
                    what.Add((p.Chords == 1 ? "1 chord that cannot be fingered in standard tuning up to the 12th fret has"
                                            : $"{p.Chords} chords that cannot be fingered in standard tuning up to the 12th fret have")
                             + " some notes moved an octave");
                lines.Add($"  {p.Name}: {string.Join("; ", what)}");
            }
            lines.Add("This applies when the band guitar or a lead channel plays on Kontakt with Shreddage.");
            return lines;
        }
    }
}
