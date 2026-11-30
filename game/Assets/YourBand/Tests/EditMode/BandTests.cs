using System.Collections.Generic;
using System.Linq;
using YourBand.Core.Band;
using YourBand.Core.Chart;
using YourBand.Core.Engine;
using YourBand.Core.Music;
using YourBand.Core.Playback;
using YourBand.Core.Songs;
using NUnit.Framework;

namespace YourBand.Core.Tests
{
    public class GuitarVoicingTests
    {
        // chords of Black Hole Sun's track (DGCFAD), played into Shreddage with plugin_probe: every one of these left all its
        // string keys silent
        static readonly int[][] Silent =
        {
            new[] { 41, 43, 55, 59, 62 }, new[] { 41, 43, 55, 59, 64 }, new[] { 41, 43, 53, 59, 64 }, new[] { 41, 43, 53, 59, 62 },
            new[] { 41, 43, 50, 53, 58, 62 }, new[] { 41, 43, 50, 55, 58, 62 }, new[] { 41, 46, 50, 55, 58, 62 }, new[] { 41, 46, 50, 53, 58, 62 },
            new[] { 42, 43, 48 }, new[] { 42, 47, 48 }, new[] { 42, 45, 48 }, new[] { 41, 43, 50, 55, 59 }, new[] { 41, 43, 48, 55, 59 },
            new[] { 41, 47, 48, 55, 59 }, new[] { 41, 45, 48, 55, 59 }, new[] { 42, 43, 48, 55, 59 }, new[] { 41, 43, 48, 53, 57 },
            new[] { 41, 43, 50, 55, 59, 64 },
            // Don't Stop Believin' (standard tuning): the G#4 needs the G string's 13th fret, past the 12th
            new[] { 45, 68, 71, 76 }, new[] { 40, 68, 71, 76 },
            new[] { 53, 57, 62, 67, 71, 76 },  // the low E string at fret 13
        };

        // and some that sounded
        static readonly int[][] Sounding =
        {
            new[] { 40, 45, 50, 55, 59, 64 }, new[] { 39, 55, 58, 63 }, new[] { 39, 44, 51, 56, 60, 63 }, new[] { 39, 46, 51, 56, 60, 63 },
            new[] { 43, 50, 55, 60 }, new[] { 40, 47, 52, 59 },
            new[] { 45, 67, 71, 76 }, new[] { 45, 66, 71, 75 }, new[] { 45, 68, 76 },
            new[] { 52, 57, 62, 67, 71, 76 },  // every string at fret 12
        };

        [Test]
        public void CanVoice_AgreesWithWhatShreddageDid()
        {
            foreach (var chord in Silent)
                Assert.IsFalse(GuitarVoicing.CanVoice(chord), string.Join(" ", chord));
            foreach (var chord in Sounding)
                Assert.IsTrue(GuitarVoicing.CanVoice(chord), string.Join(" ", chord));
        }

        [Test]
        public void Voice_LeavesAChordThatCanBeFingeredAsItIs()
        {
            foreach (var chord in Sounding)
            {
                var voiced = GuitarVoicing.Voice(chord);
                CollectionAssert.AreEqual(chord.OrderBy(p => p), voiced.Values.OrderBy(p => p), string.Join(" ", chord));
            }
        }

        [Test]
        public void Voice_MakesEveryChordShreddageLeftSilentVoiceable_KeepingItsNotes()
        {
            foreach (var chord in Silent)
            {
                var voiced = GuitarVoicing.Voice(chord);
                Assert.IsTrue(GuitarVoicing.CanVoice(voiced.Values.Distinct().ToList()), string.Join(" ", chord));
                // every note is still there, at most an octave or two away, but for the odd one left out
                Assert.GreaterOrEqual(voiced.Count, chord.Length - 1, string.Join(" ", chord));
                foreach (var (from, to) in voiced)
                    Assert.AreEqual(0, (to - from) % 12, from + " -> " + to);
            }
            // F2 and G2 together: the G goes up onto the G3 already there, the F2 stays
            var g7 = GuitarVoicing.Voice(new[] { 41, 43, 55, 59, 62 });
            CollectionAssert.AreEqual(new[] { 41, 55, 59, 62 }, g7.Values.Distinct().OrderBy(p => p));
            Assert.AreEqual(55, g7[43]);
        }

        [Test]
        public void Fold_PutsANoteInShreddagesRange()
        {
            Assert.AreEqual(50, GuitarVoicing.Fold(38));  // a drop D's low D
            Assert.AreEqual(67, GuitarVoicing.Fold(79));  // G5 is a keyswitch
            Assert.AreEqual(66, GuitarVoicing.Fold(78));
            Assert.AreEqual(76, GuitarVoicing.Fold(76));
            Assert.AreEqual(39, GuitarVoicing.Fold(39));
        }
    }

    public class ShreddageRangeTests
    {
        static Song SongWith(params TrackNote[] notes)
        {
            var song = new Song();
            var track = new SongTrack { Index = 0, Name = "Guitar", Kind = "guitar" };
            track.Notes.AddRange(notes);
            song.Tracks.Add(track);
            return song;
        }

        static TrackNote Note(double at, int pitch) => new TrackNote { AtQuarter = at, Quarters = 1, Pitch = pitch };

        [Test]
        public void ASongInRange_HasNoWarning()
        {
            // E2 (the low E string) to E5 (the high E string's 12th fret), and an open G chord
            var song = SongWith(Note(0, 40), Note(1, 76), Note(2, 43), Note(2, 47), Note(2, 50), Note(2, 55), Note(2, 59), Note(2, 67));
            CollectionAssert.IsEmpty(ShreddageRange.Check(song));
            CollectionAssert.IsEmpty(ShreddageRange.Warnings(song));
        }

        [Test]
        public void DropD_HighNotes_AndUnfingerableChords_AreCounted()
        {
            var song = SongWith(
                Note(0, 38), Note(1, 38),                // drop D's low D2, twice: below D#2
                Note(2, 79),                             // G5: above E5
                Note(3, 41), Note(3, 43), Note(3, 55),   // F2 G2 G3: F2 and G2 only fit the low E string
                Note(4, 45), Note(4, 52));               // a double stop is not a chord
            var report = ShreddageRange.Check(song).Single();
            Assert.AreEqual("Guitar (track 1)", report.Name);
            Assert.AreEqual(2, report.Below);
            Assert.AreEqual(1, report.Above);
            Assert.AreEqual(1, report.Chords);

            song.Info.Tuning = new List<string> { "D2", "A2", "D3", "G3", "B3", "E4" };
            var warnings = ShreddageRange.Warnings(song);
            StringAssert.Contains("D#2 to E5", warnings[0]);
            Assert.IsTrue(warnings.Any(w => w.Contains("tuned D2 A2 D3 G3 B3 E4")), string.Join("\n", warnings));
            Assert.IsTrue(warnings.Any(w => w.Contains("2 notes below D#2 play an octave higher") && w.Contains("1 note above E5 plays")
                                            && w.Contains("1 chord that cannot be fingered")), string.Join("\n", warnings));
        }

        [Test]
        public void AnUltimateGuitarSong_IsCheckedOnItsStrummedChords()
        {
            // no tracks: the chord shapes on the song's strings; a D with its low string tuned down to D2 (drop D)
            var song = new Song();
            song.Info.Tuning = new List<string> { "D2", "A2", "D3", "G3", "B3", "E4" };
            song.Voicings.Add(new Voicing { Id = "D-000232", Chord = "D", Frets = { 0, 0, 0, 2, 3, 2 } });
            song.Chords.Add(new ChordEvent { Name = "D", AtQuarter = 0, Quarters = 4, Voicing = "D-000232" });
            var report = ShreddageRange.Check(song).Single();
            Assert.AreEqual("the strummed chords", report.Name);
            Assert.AreEqual(1, report.Below);
        }
    }

    public class ChordTests
    {
        static int[] Of(string name) => Chord.Parse(name).Intervals.ToArray();

        [Test]
        public void Parse_ReadsCommonChordNames()
        {
            CollectionAssert.AreEqual(new[] { 0, 3, 7 }, Of("Bm"));
            Assert.AreEqual(11, Chord.Parse("Bm").Root);
            CollectionAssert.AreEqual(new[] { 0, 4, 7 }, Of("A"));
            CollectionAssert.AreEqual(new[] { 0, 3, 7, 10 }, Of("F#m7"));
            Assert.AreEqual(6, Chord.Parse("F#m7").Root);
            CollectionAssert.AreEqual(new[] { 0, 4, 7, 11 }, Of("Cmaj7"));
            CollectionAssert.AreEqual(new[] { 0, 4, 7, 10 }, Of("G7"));
            CollectionAssert.AreEqual(new[] { 0, 5, 7 }, Of("Dsus4"));
            CollectionAssert.AreEqual(new[] { 0, 2, 7 }, Of("Asus2"));
            CollectionAssert.AreEqual(new[] { 0, 3, 6, 10 }, Of("Am7b5"));
            CollectionAssert.AreEqual(new[] { 0, 7 }, Of("E5"));
            CollectionAssert.AreEqual(new[] { 0, 4, 7, 14 }, Of("Cadd9"));
            CollectionAssert.AreEqual(new[] { 0, 3, 6, 9 }, Of("Bdim7"));
            CollectionAssert.AreEqual(new[] { 0, 4, 8 }, Of("Caug"));
            CollectionAssert.AreEqual(new[] { 0, 4, 7, 9 }, Of("C6"));
            CollectionAssert.AreEqual(new[] { 0, 4, 7, 10, 14 }, Of("D9"));
            Assert.AreEqual(10, Chord.Parse("Bb").Root);
            Assert.IsTrue(Chord.Parse("Em").IsMinor);
        }

        [Test]
        public void Parse_SlashChordsKeepTheirBass()
        {
            var c = Chord.Parse("G/B");
            Assert.AreEqual(7, c.Root);
            Assert.AreEqual(11, c.Bass);
            Assert.AreEqual(2, Chord.Parse("D").Bass);
        }

        [Test]
        public void Parse_RefusesWhatIsNotAChord()
        {
            Assert.IsFalse(Chord.TryParse("Verse", out _));
            Assert.IsFalse(Chord.TryParse("N.C.", out _));
            Assert.IsFalse(Chord.TryParse("", out _));
        }
    }

    public class ArrangerTests
    {
        static Arrangement Demo(string style = "Ballad") =>
            Arranger.Arrange(new SongChart(DemoSong.Create()), BandStyle.Named(style));

        [Test]
        public void Drums_PlayEveryBarWithCrashesAndFills()
        {
            var a = Demo();
            var drums = a.Part(BandPart.Drums).ToList();
            // a crash on each section's first bar (6 sections) and on the last bar
            Assert.AreEqual(7, drums.Count(n => n.Pitch == Drum.Crash));
            Assert.IsTrue(drums.Any(n => n.Pitch == Drum.Crash && n.AtQuarter == 16));  // the verse
            // the intro and verse are quiet: side stick; the chorus has the snare
            Assert.IsTrue(drums.Any(n => n.Pitch == Drum.SideStick && n.AtQuarter == 17));
            Assert.IsTrue(drums.Any(n => n.Pitch == Drum.Snare && n.AtQuarter == 49));
            // a fill in the last beat before the verse: four sixteenths from 15, no hats there
            CollectionAssert.AreEqual(new[] { 15, 15.25, 15.5, 15.75 },
                drums.Where(n => n.AtQuarter >= 15 && n.AtQuarter < 16 && n.Pitch != Drum.Kick).Select(n => n.AtQuarter));
            // every bar has a kick on its first beat
            for (int bar = 0; bar < 36; ++bar)
                Assert.IsTrue(drums.Any(n => n.Pitch == Drum.Kick && n.AtQuarter == bar * 4), "bar " + bar);
        }

        [Test]
        public void Bass_PlaysRootsInRangeAndWalksIntoChanges()
        {
            var bass = Demo().Part(BandPart.Bass).ToList();
            Assert.IsTrue(bass.All(n => n.Pitch >= Arranger.BassLow - 1 && n.Pitch <= Arranger.BassHigh + 8));
            Assert.AreEqual(31, bass.First().Pitch);  // G1, the first chord's root
            // bar 0 is G, bar 1 is D (D2 is 38): beat 4 of bar 0 walks in from a half step below
            Assert.AreEqual(37, bass.First(n => n.AtQuarter == 3).Pitch);
            // bars 10 and 11 are one C: no walk in the middle of it
            Assert.AreEqual(36, bass.First(n => n.AtQuarter == 43).Pitch);
            // notes never last past their chord
            Assert.IsTrue(bass.All(n => n.Quarters > 0 && n.Quarters <= 4));
        }

        [Test]
        public void Keys_VoiceChordsCloseAndSmoothly()
        {
            var keys = Demo().Part(BandPart.Keys).ToList();
            Assert.IsTrue(keys.All(n => n.Pitch >= Arranger.KeysLow && n.Pitch <= Arranger.KeysHigh));
            var first = keys.Where(n => n.AtQuarter == 0).Select(n => n.Pitch % 12).OrderBy(p => p).ToArray();
            CollectionAssert.AreEqual(new[] { 2, 7, 11 }, first);  // G B D
            // from one chord to the next, no note jumps more than a fifth
            var times = keys.Select(n => n.AtQuarter).Distinct().OrderBy(t => t).ToList();
            for (int i = 1; i < times.Count; ++i)
            {
                var a = keys.Where(n => n.AtQuarter == times[i - 1]).Select(n => n.Pitch).ToList();
                var b = keys.Where(n => n.AtQuarter == times[i]).Select(n => n.Pitch).ToList();
                Assert.IsTrue(b.All(x => a.Min(y => System.Math.Abs(x - y)) <= 7), "at " + times[i]);
            }
        }

        [Test]
        public void ASongWithoutAPattern_GetsTheCommonStrum_ShownAndPlayed()
        {
            var song = DemoSong.Create();
            song.Riffs.Clear();
            song.Strumming.Clear();
            var chart = new SongChart(song);
            Assert.AreSame(SongChart.DefaultStrum, chart.PatternsFor(song.Sections[0]).Single());
            Assert.AreEqual(0, song.Strumming.Count);  // (the song itself is not changed)
            var a = Arranger.Arrange(chart, BandStyle.Named("Ballad"));
            var bar = a.Strokes.Where(s => s.AtQuarter < 4 - 1e-6).ToList();
            CollectionAssert.AreEqual(new[] { 0.0, 1.0, 1.5, 2.5, 3.0, 3.5 }, bar.Select(s => s.AtQuarter));
            CollectionAssert.AreEqual(new[] { false, false, true, true, false, true }, bar.Select(s => s.Up));
        }

        static Song TwoChordsInABar(double change)
        {
            var song = DemoSong.Create();
            song.Riffs.Clear();
            song.Strumming.Clear();
            song.Chords.RemoveAll(c => c.AtQuarter < 4);
            song.Chords.Add(new ChordEvent { Name = "G", AtQuarter = 0, Quarters = change });
            song.Chords.Add(new ChordEvent { Name = "C", AtQuarter = change, Quarters = 4 - change });
            song.Chords.Sort((a, b) => a.AtQuarter.CompareTo(b.AtQuarter));
            return song;
        }

        [Test]
        public void ANewChord_IsStruckWhereThePatternRests()
        {
            // the common strum rests on beat 3, where the chord changes: a downstroke there
            var a = Arranger.Arrange(new SongChart(TwoChordsInABar(2)), BandStyle.Named("Ballad"));
            var bar = a.Strokes.Where(s => s.AtQuarter < 4 - 1e-6).ToList();
            CollectionAssert.AreEqual(new[] { 0.0, 1.0, 1.5, 2.0, 2.5, 3.0, 3.5 }, bar.Select(s => s.AtQuarter));
            Assert.IsFalse(bar[3].Up);
        }

        [Test]
        public void ANewChord_ASixteenthAfterADownstroke_IsStruckUp()
        {
            var a = Arranger.Arrange(new SongChart(TwoChordsInABar(1.25)), BandStyle.Named("Ballad"));
            Assert.IsTrue(a.Strokes.Single(s => System.Math.Abs(s.AtQuarter - 1.25) < 1e-6).Up);
        }

        [Test]
        public void ANewChord_InAGuitarProSong_KeepsItsOwnStrokes()
        {
            var song = TwoChordsInABar(2);
            song.Tracks.Add(new SongTrack { Index = 0, Name = "Guitar", Kind = "guitar" });
            var a = Arranger.Arrange(new SongChart(song), BandStyle.Named("Ballad"));
            Assert.IsFalse(a.Strokes.Any(s => System.Math.Abs(s.AtQuarter - 2) < 1e-6));
        }

        [Test]
        public void ASongWithoutAPattern_OutsideFourFour_HasNoPatternToShow()
        {
            var song = DemoSong.Create();
            song.Strumming.Clear();
            song.Tempo = new TempoMap(120, new TimeSignature(3, 4));
            Assert.AreEqual(0, new SongChart(song).PatternsFor(song.Sections[0]).Count);
        }

        [Test]
        public void Arrangement_PlaysAPatternsPlayedStrokesWhenItHasThem_AndNotTheShortPatternItShows()
        {
            var song = DemoSong.Create();
            song.Riffs.Clear();
            song.Strumming.Clear();
            // shown: a downstroke on every eighth; played: a bar of one stroke, then a bar of eight, over and over
            var pattern = new StrumPattern { Subdivision = 8 };
            for (int i = 0; i < 8; ++i)
                pattern.Strokes.Add(Stroke.Down);
            pattern.Played = new System.Collections.Generic.List<Stroke> { Stroke.Down, Stroke.Rest, Stroke.Rest, Stroke.Rest, Stroke.Rest, Stroke.Rest, Stroke.Rest, Stroke.Rest };
            for (int i = 0; i < 8; ++i)
                pattern.Played.Add(Stroke.Down);
            song.Strumming.Add(pattern);
            var a = Arranger.Arrange(new SongChart(song), BandStyle.Named("Ballad"));
            int InBar(int bar) => a.Strokes.Count(st => st.AtQuarter > 4 * bar - 1e-6 && st.AtQuarter < 4 * bar + 4 - 1e-6);
            Assert.AreEqual(1, InBar(0));
            Assert.AreEqual(8, InBar(1));
            Assert.AreEqual(1, InBar(2));
            Assert.AreEqual(8, pattern.Strokes.Count);  // (what is shown is untouched)
        }

        [Test]
        public void Arrangement_PlaysASongsTabAsATrack_RingingAndWithoutStrummingOverIt()
        {
            var song = DemoSong.Create();
            song.Riffs.Clear();
            // a chord at 0 (three strings), single notes at 1 and 2, a chord again at 4 (the strumming is back by 3)
            var riff = new Riff { Name = "tab" };
            foreach (var str in new[] { 0, 1, 2 })
                riff.Notes.Add(new TabNote { StringIndex = str, Fret = 2, AtQuarter = 0, Quarters = 1 });
            riff.Notes.Add(new TabNote { StringIndex = 1, Fret = 0, AtQuarter = 1, Quarters = 1 });
            riff.Notes.Add(new TabNote { StringIndex = 2, Fret = 2, AtQuarter = 2, Quarters = 1 });
            foreach (var str in new[] { 0, 1, 2 })
                riff.Notes.Add(new TabNote { StringIndex = str, Fret = 2, AtQuarter = 4, Quarters = 1 });
            song.Riffs.Add(riff);
            var a = Arranger.Arrange(new SongChart(song), BandStyle.Named("Ballad"));
            Assert.AreEqual(0, a.SingleSpans.Count);
            Assert.IsFalse(a.Notes.Any(n => n.Single));
            // every note of the tab is picked: the three strings at 0, the two single notes, the three strings at 4
            Assert.AreEqual(8, a.Picks.Count);
            // the single note on the A string rings on until the same string is struck, not for its one quarter
            var ringing = a.Part(BandPart.Guitar).Single(n => n.Pitch == 45 && System.Math.Abs(n.AtQuarter - 1) < 1e-6);
            Assert.Greater(ringing.Quarters, 1.5);
            // no strumming over the tab (0 to 5), and strumming again after it, on a chord held from there
            Assert.IsFalse(a.Strokes.Any(st => st.AtQuarter < 5.0 - 1e-6));
            Assert.IsTrue(a.Strokes.Any(st => st.AtQuarter >= 5.0 - 1e-6));
            Assert.IsTrue(a.Voicings.Any(v => v.AtQuarter >= 5.0 - 1e-6));
            CollectionAssert.AreEqual(a.Voicings.OrderBy(v => v.AtQuarter).Select(v => v.AtQuarter), a.Voicings.Select(v => v.AtQuarter));
            // the guitarist's hands stay on the chart's chords: only a whole track gives them its own
            Assert.AreEqual(0, a.Holds.Count);
        }

        [Test]
        public void Arrangement_PlaysTheSongsOtherInstrumentsOnTheTwoLeadChannels()
        {
            var song = DemoSong.Create();
            var harmonica = new SongPart { Name = "Harmonica", Program = 22, Voice = 1 };
            harmonica.Notes.Add(new PartNote { Pitch = 72, AtQuarter = 4, Quarters = 1.5, Velocity = 90 });
            harmonica.Notes.Add(new PartNote { Pitch = 74, AtQuarter = 5.5, Quarters = 0.5 });
            var lead = new SongPart { Name = "Guitar 1", Voice = 2 };
            lead.Notes.Add(new PartNote { Pitch = 64, AtQuarter = 8, Quarters = 1 });
            var vocal = new SongPart { Name = "Vocal", Role = "vocal", Voice = 0 };  // not played
            vocal.Notes.Add(new PartNote { Pitch = 60, AtQuarter = 0, Quarters = 1 });
            song.Parts.AddRange(new[] { harmonica, lead, vocal });
            var a = Arranger.Arrange(new SongChart(song), BandStyle.Named("Ballad"));
            Assert.AreEqual(2, a.Part(BandPart.Lead1).Count());
            Assert.AreEqual(72, a.Part(BandPart.Lead1).First().Pitch);
            Assert.AreEqual(90, a.Part(BandPart.Lead1).First().Velocity);
            Assert.AreEqual(1, a.Part(BandPart.Lead2).Count());
            CollectionAssert.AreEqual(new[] { "Harmonica", "Guitar 1" }, a.LeadNames);
            // the engine: parts 4 and 5, and what they play
            var (_, message) = EngineProtocol.Read(EngineProtocol.Load("x", song.Tempo, a, ""));
            Assert.AreEqual(2, message["notes"].Count(n => (int)n[0] == 4));
            Assert.AreEqual(1, message["notes"].Count(n => (int)n[0] == 5));
            Assert.AreEqual("Harmonica", (string)message["leads"][0]);
            // the song file keeps them
            var again = SongJson.Read(SongJson.Write(song));
            Assert.AreEqual(3, again.Parts.Count);
            Assert.AreEqual(1, again.Parts[0].Voice);
            Assert.AreEqual(2, again.Parts[0].Notes.Count);
        }

        [Test]
        public void Guitar_LetsGoABitBeforeTheChordChanges()
        {
            var song = DemoSong.Create();
            song.Riffs.Clear();
            var a = Arranger.Arrange(new SongChart(song), BandStyle.Named("Ballad"));
            // every chord but the last: its strings end 70 ms (of the tempo) before the next chord starts
            foreach (var chord in song.Chords.Take(song.Chords.Count - 1))
            {
                var end = chord.AtQuarter + chord.Quarters;
                var latest = a.Part(BandPart.Guitar).Where(n => n.AtQuarter >= chord.AtQuarter && n.AtQuarter < end - 0.2)
                    .Max(n => n.AtQuarter + n.Quarters);
                Assert.LessOrEqual(latest, end - 0.07 * song.Tempo.BpmAt(end) / 60.0 + 1e-6, chord.Name + " at " + chord.AtQuarter);
            }
        }

        [Test]
        public void Arrangement_FollowsChordChangesInsideABar()
        {
            var song = DemoSong.Create();
            song.Chords.Clear();
            song.Chords.Add(new ChordEvent { Name = "C", AtQuarter = 0, Quarters = 3 });
            song.Chords.Add(new ChordEvent { Name = "F", AtQuarter = 3, Quarters = 1 });
            song.Chords.Add(new ChordEvent { Name = "G", AtQuarter = 4, Quarters = 4 });
            song.Sections.Clear();
            song.Lyrics.Clear();
            song.Riffs.Clear();
            var a = Arranger.Arrange(new SongChart(song), BandStyle.Named("Ballad"));
            var bassAt3 = a.Part(BandPart.Bass).Single(n => n.AtQuarter == 3);
            Assert.AreEqual(29, bassAt3.Pitch);  // F1: the change, not a walk
            Assert.IsTrue(a.Part(BandPart.Keys).Any(n => n.AtQuarter == 3 && n.Pitch % 12 == 5));
            Assert.IsTrue(a.Part(BandPart.Keys).Where(n => n.AtQuarter == 2).All(n => n.AtQuarter + n.Quarters <= 3 + 1e-9));
        }

        [Test]
        public void Guitar_StrumsTheSongsPatternOnItsShapes()
        {
            var song = DemoSong.Create();
            song.Riffs.Clear();  // (the demo's lick is single-string notes, which the guitar plays instead of strumming)
            var guitar = Arranger.Arrange(new SongChart(song), BandStyle.Named("Ballad")).Part(BandPart.Guitar).ToList();
            // the intro's pattern is D-DU-UDU on G (320003): strokes at 0, 1, 1.5, 2.5, 3, 3.5
            CollectionAssert.AreEqual(new[] { 0, 1, 1.5, 2.5, 3, 3.5 },
                guitar.Where(n => n.AtQuarter < 4).Select(n => System.Math.Round(n.AtQuarter * 2) / 2).Distinct());
            // a downstroke: every string of the shape, low to high, 12 ms apart at 96 BPM
            var down = guitar.Where(n => n.AtQuarter < 0.5).ToList();
            CollectionAssert.AreEqual(new[] { 43, 47, 50, 55, 59, 67 }, down.Select(n => n.Pitch));
            Assert.AreEqual(0.012 * 96 / 60, down[1].AtQuarter - down[0].AtQuarter, 1e-9);
            // an upstroke: the top four strings, high to low, lighter
            var up = guitar.Where(n => n.AtQuarter >= 1.5 && n.AtQuarter < 2).ToList();
            CollectionAssert.AreEqual(new[] { 67, 59, 55, 50 }, up.Select(n => n.Pitch));
            Assert.Less(up.Max(n => n.Velocity), down.Min(n => n.Velocity));
            // each string rings until it is struck again: the low G from 0 until the downstroke on 1
            Assert.AreEqual(1 - 0.01, down[0].Quarters, 1e-9);
            // and no note of a string reaches the next on that string
            foreach (var onPitch in guitar.GroupBy(n => n.Pitch))
            {
                var notes = onPitch.OrderBy(n => n.AtQuarter).ToList();
                for (int i = 1; i < notes.Count; ++i)
                    Assert.LessOrEqual(notes[i - 1].AtQuarter + notes[i - 1].Quarters, notes[i].AtQuarter + 1e-9);
            }
        }

        [Test]
        public void Guitar_FindsAShapeForAChordTheSongHasNone()
        {
            CollectionAssert.AreEqual(new[] { 2, 4, 4, 2, 2, 2 }, Arranger.GuitarShape(Chord.Parse("F#m")));  // E shape, fret 2
            CollectionAssert.AreEqual(new[] { -1, 3, 5, 5, 5, 3 }, Arranger.GuitarShape(Chord.Parse("C")));   // A shape, fret 3
            CollectionAssert.AreEqual(new[] { 0, 2, 2, 1, 0, 0 }, Arranger.GuitarShape(Chord.Parse("E")));     // open
            CollectionAssert.AreEqual(new[] { -1, 0, 2, 0, 2, 0 }, Arranger.GuitarShape(Chord.Parse("A7")));
            CollectionAssert.AreEqual(new[] { 40, 45, 50, 55, 59, 64 }, Arranger.OpenStrings(new SongInfo()));
            CollectionAssert.AreEqual(new[] { 38, 45, 50, 55, 59, 64 },
                Arranger.OpenStrings(new SongInfo { Tuning = { [0] = "D2" } }));  // drop D
        }

        [Test]
        public void Capo_PutsTheWholeBandThatMuchHigher()
        {
            var song = DemoSong.Create();
            var plain = Arranger.Arrange(new SongChart(song), BandStyle.Named("Ballad"));
            song.Info.Capo = 2;
            var capo = Arranger.Arrange(new SongChart(song), BandStyle.Named("Ballad"));
            foreach (var part in new[] { BandPart.Bass, BandPart.Keys, BandPart.Guitar })
                CollectionAssert.AreEqual(plain.Part(part).Select(n => n.Pitch + 2), capo.Part(part).Select(n => n.Pitch), part.ToString());
            CollectionAssert.AreEqual(plain.Part(BandPart.Drums).Select(n => n.Pitch), capo.Part(BandPart.Drums).Select(n => n.Pitch));
        }

        [Test]
        public void Styles_AllArrangeTheDemo()
        {
            foreach (var style in BandStyle.All)
            {
                var a = Demo(style.Name);
                Assert.AreEqual(style.Name, a.Style);
                Assert.Greater(a.Part(BandPart.Drums).Count(), 36 * 8);
                Assert.Greater(a.Part(BandPart.Bass).Count(), 36);
                Assert.Greater(a.Part(BandPart.Keys).Count(), 36 * 3);
            }
            Assert.AreEqual("Ballad", Arranger.DefaultStyle(DemoSong.Create()).Name);
        }
    }

    public class EngineProtocolTests
    {
        [Test]
        public void Load_ListsNotesCompactly()
        {
            var song = DemoSong.Create();
            var a = Arranger.Arrange(new SongChart(song));
            var line = EngineProtocol.Load(song.Info.Title, song.Tempo, a, "2 - E_PIANO/1 - EP-Mark I");
            StringAssert.DoesNotContain("\n", line);
            var (type, message) = EngineProtocol.Read(line);
            Assert.AreEqual("load", type);
            Assert.AreEqual(a.Notes.Count, message["notes"].Count());
            Assert.AreEqual(96.0, (double)message["tempos"][0][1]);
            var first = message["notes"][0];
            Assert.AreEqual(5, first.Count());
            Assert.IsTrue(message["notes"].Any(n => (int)n[0] == 3), "the guitar is part 3");
            Assert.IsNull(EngineProtocol.Read("not json").type);
            // the song by its file name: the engine keeps its sounds under it
            Assert.AreEqual("", (string)message["song"]);
            var (_, named) = EngineProtocol.Read(EngineProtocol.Load(song.Info.Title, song.Tempo, a, "", "", "redbud-tree-gpx"));
            Assert.AreEqual("redbud-tree-gpx", (string)named["song"]);
            CollectionAssert.AreEqual(new[] { "Ballad", "Rock", "Pop" }, named["styles"].Select(s => (string)s["name"]));
            // the musicians' places on stage, as the instruments' pans
            var (stageType, stage) = EngineProtocol.Read(EngineProtocol.Stage(new Dictionary<string, double> { ["rhythm"] = -0.4321, ["drums"] = 0 }));
            Assert.AreEqual("stage", stageType);
            Assert.AreEqual(-0.432, (double)stage["pans"]["rhythm"], 1e-9);
            Assert.AreEqual("5 - ORGANS/4 - ROCK B3", (string)named["styles"][1]["keys"]);
        }

        [Test]
        public void TransportMessages_CarryTheirValues()
        {
            var (type, play) = EngineProtocol.Read(EngineProtocol.Play(16, 4));
            Assert.AreEqual("play", type);
            Assert.AreEqual(16.0, (double)play["from"]);
            Assert.AreEqual(4.0, (double)play["countIn"]);
            var (_, mix) = EngineProtocol.Read(EngineProtocol.Mix(BandPart.Keys, 0.45));
            Assert.AreEqual("keys", (string)mix["part"]);
            Assert.AreEqual(0.45, (double)mix["gain"], 1e-9);
            Assert.AreEqual("seek", EngineProtocol.Read(EngineProtocol.Seek(8)).type);
            // every style names a keyboard sound and a level for it
            Assert.IsTrue(BandStyle.All.All(st => st.KeysSound.Contains("/") && st.KeysGain > 0));
        }

        [Test]
        public void Clock_WorksOutThePositionNow()
        {
            var clock = new ClockSnapshot(8, 1000, 2, true, double.NaN, 1000);
            Assert.AreEqual(9, clock.QuarterAt(1500), 1e-9);
            var stopped = new ClockSnapshot(8, 1000, 0, false, double.NaN, 1000);
            Assert.AreEqual(8, stopped.QuarterAt(5000));
        }

        [Test]
        public void LocalTransport_CountsInThenPlays()
        {
            double now = 0;
            var t = new LocalTransport(new TempoMap(120, TimeSignature.FourFour), () => now);
            t.Play(8, 4);
            Assert.AreEqual(4, t.Quarter, 1e-9);
            Assert.AreEqual(8, t.CountInUntil);
            now = 2.5;  // 5 quarters later
            Assert.AreEqual(9, t.Quarter, 1e-9);
            Assert.IsTrue(double.IsNaN(t.CountInUntil));
            t.Pause();
            Assert.IsFalse(t.Playing);
        }
    }
}
