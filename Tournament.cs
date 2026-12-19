// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// The tournament: every finished match, kept in a file, and what follows from them.
//
// There is no schedule: anybody may play for any team at any time. The rules:
//   - A round lasts one day (from RoundStartHour to the same hour of the next day).
//   - Each pairing of two teams is worth PointsPerPairing points per round, no matter how often
//     it is played: each team gets the part of them that corresponds to its part of the won
//     matches, rounded half up. One match: 10 to 0; one win each: 5 to 5.
//   - So a team can only get the largest possible number of points by playing all others.
//   - Logos shrink with the number of matches of their team in this round (see LogoScale), so
//     that teams that were seldom chosen attract more attention.
//
// File: one line per match, appended and flushed to the disk as soon as the match is
// decided. Everything else is computed from that, so the file can be corrected by hand while
// the app is not running.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Text;

    /// <summary>
    /// A finished match
    /// </summary>
    internal sealed class MatchResult
    {
        public DateTimeOffset Time;
        public readonly string[] Teams = new string[2];   // ids; player 1, player 2
        public readonly int[] Score = new int[2];

        public int ScoreOf(string team)
        {
            return this.Score[this.Teams[0] == team ? 0 : 1];
        }
    }

    /// <summary>
    /// A team's place in a round
    /// </summary>
    internal sealed class Standing
    {
        public HabitatAssembly Team;
        public int Rank;      // the same for teams with the same points
        public int Points;
        public int Matches;
    }

    internal sealed class Tournament
    {
        public const int PointsPerPairing = 10;

        /// <summary>
        /// A round ends in the early morning, not at midnight, when people are still playing
        /// </summary>
        private const int RoundStartHour = 6;

        // --- size of the logos ---
        private const double ShrinkAtTenMatches = 0.25;
        private const double MaxShrink = 0.5;             // reached after 120 matches

        private const string Header = "time;team1;team2;score1;score2";

        private sealed class Pairing
        {
            public string First, Second;                  // ids in alphabetical order
            public int Matches;
            public int FirstWins;
        }

        private readonly string path;
        private readonly Func<DateTimeOffset> clock;
        private readonly List<MatchResult> matches = new List<MatchResult>();
        private readonly List<MatchResult> unsaved = new List<MatchResult>();

        // the current round, computed from the matches
        private readonly Dictionary<Tuple<string, string>, Pairing> pairings = new Dictionary<Tuple<string, string>, Pairing>();
        private readonly Dictionary<string, int> matchesOfTeam = new Dictionary<string, int>();
        private DateTime countedRound = DateTime.MinValue;

        private bool isLoaded;
        private int unreadableLines;
        private string error;

        /// <param name="path">file with the matches; created with the first one</param>
        /// <param name="clock">current time; null = that of the system</param>
        public Tournament(string path, Func<DateTimeOffset> clock = null)
        {
            this.path = path;
            this.clock = clock ?? (() => DateTimeOffset.Now);
            this.Save();
        }

        /// <summary>
        /// Folder for everything that has to outlive the app and a new build of it:
        /// Documents\HaveOne, or the one in the environment variable HAVEONE_DATA
        /// </summary>
        public static string Folder
        {
            get
            {
                string folder = Environment.GetEnvironmentVariable("HAVEONE_DATA");
                if (!string.IsNullOrEmpty(folder))
                    return folder;
                string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                return Path.Combine(documents.Length > 0 ? documents : AppDomain.CurrentDomain.BaseDirectory, "HaveOne");
            }
        }

        /// <summary>
        /// What is wrong with the file, null if nothing is: somebody should see to it
        /// </summary>
        public string Problem
        {
            get
            {
                if (this.error != null)
                    return this.error;
                return this.unreadableLines > 0 ? Lang.Concat(this.unreadableLines, Lang.Pair(" ZEILE(N) DER TURNIERDATEI NICHT LESBAR", " LINE(S) OF THE TOURNAMENT FILE UNREADABLE")) : null;
            }
        }

        /// <summary>
        /// Day on which the current round began
        /// </summary>
        public DateTime CurrentRound
        {
            get { return RoundOf(this.clock()); }
        }

        private static DateTime RoundOf(DateTimeOffset time)
        {
            return time.DateTime.AddHours(-RoundStartHour).Date;
        }

        // ---------------------------------------------------------------------
        // matches
        // ---------------------------------------------------------------------

        /// <summary>
        /// Adds a finished match and saves it
        /// </summary>
        public void Record(string team1, string team2, int score1, int score2)
        {
            var match = new MatchResult { Time = this.clock() };
            match.Teams[0] = team1;
            match.Teams[1] = team2;
            match.Score[0] = score1;
            match.Score[1] = score2;
            this.matches.Add(match);
            this.unsaved.Add(match);
            this.countedRound = DateTime.MinValue;
            this.Save();
        }

        /// <summary>
        /// The latest matches between two teams, also of former rounds, the newest one first
        /// </summary>
        public List<MatchResult> LastMatches(string a, string b, int count)
        {
            var result = new List<MatchResult>();
            for (int i = this.matches.Count - 1; i >= 0 && result.Count < count; i--)
            {
                string[] teams = this.matches[i].Teams;
                if ((teams[0] == a && teams[1] == b) || (teams[0] == b && teams[1] == a))
                    result.Add(this.matches[i]);
            }

            return result;
        }

        // ---------------------------------------------------------------------
        // current round
        // ---------------------------------------------------------------------

        /// <summary>
        /// How often a team has played in this round
        /// </summary>
        public int MatchesOf(string team)
        {
            this.CountRound();
            int count;
            return this.matchesOfTeam.TryGetValue(team, out count) ? count : 0;
        }

        /// <summary>
        /// How often two teams have played against each other in this round
        /// </summary>
        public int MatchesBetween(string a, string b)
        {
            Pairing pairing = this.PairingOf(a, b);
            return pairing == null ? 0 : pairing.Matches;
        }

        /// <summary>
        /// Points a team has got in this round from its matches against another one
        /// </summary>
        public int PointsAgainst(string team, string opponent)
        {
            Pairing pairing = this.PairingOf(team, opponent);
            return pairing == null ? 0 : PointsFor(pairing, team);
        }

        private static int PointsFor(Pairing pairing, string team)
        {
            int wins = pairing.First == team ? pairing.FirstWins : pairing.Matches - pairing.FirstWins;
            return (int)Math.Round((double)PointsPerPairing * wins / pairing.Matches, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Size of a team's logo compared with that of a team without a match in this round:
        /// shrinks with the logarithm of the number of matches
        /// </summary>
        public double LogoScale(string team)
        {
            return 1 - Math.Min(MaxShrink, ShrinkAtTenMatches * Math.Log(1 + this.MatchesOf(team)) / Math.Log(11));
        }

        /// <summary>
        /// The teams that have played in this round, the best one first
        /// </summary>
        public List<Standing> Standings(IEnumerable<HabitatAssembly> teams)
        {
            this.CountRound();
            var result = new List<Standing>();
            foreach (HabitatAssembly team in teams)
            {
                int count = this.MatchesOf(team.Id);
                if (count == 0)
                    continue;

                var standing = new Standing { Team = team, Matches = count };
                foreach (Pairing pairing in this.pairings.Values)
                {
                    if (pairing.First == team.Id || pairing.Second == team.Id)
                        standing.Points += PointsFor(pairing, team.Id);
                }

                result.Add(standing);
            }

            result.Sort((x, y) => x.Points != y.Points ? y.Points.CompareTo(x.Points)
                                                       : string.Compare(x.Team.ShortName, y.Team.ShortName, StringComparison.CurrentCultureIgnoreCase));
            for (int i = 0; i < result.Count; i++)
                result[i].Rank = i > 0 && result[i].Points == result[i - 1].Points ? result[i - 1].Rank : i + 1;
            return result;
        }

        private Pairing PairingOf(string a, string b)
        {
            this.CountRound();
            Pairing pairing;
            return this.pairings.TryGetValue(KeyOf(a, b), out pairing) ? pairing : null;
        }

        private static Tuple<string, string> KeyOf(string a, string b)
        {
            return string.CompareOrdinal(a, b) < 0 ? Tuple.Create(a, b) : Tuple.Create(b, a);
        }

        /// <summary>
        /// Counts the matches of the current round, if there is a new match or a new round
        /// </summary>
        private void CountRound()
        {
            DateTime round = this.CurrentRound;
            if (round == this.countedRound)
                return;

            this.countedRound = round;
            this.pairings.Clear();
            this.matchesOfTeam.Clear();
            foreach (MatchResult match in this.matches)
            {
                if (RoundOf(match.Time) != round)
                    continue;

                Tuple<string, string> key = KeyOf(match.Teams[0], match.Teams[1]);
                Pairing pairing;
                if (!this.pairings.TryGetValue(key, out pairing))
                {
                    pairing = new Pairing { First = key.Item1, Second = key.Item2 };
                    this.pairings[key] = pairing;
                }

                pairing.Matches++;
                if (match.ScoreOf(pairing.First) > match.ScoreOf(pairing.Second))
                    pairing.FirstWins++;

                foreach (string team in match.Teams)
                {
                    int count;
                    this.matchesOfTeam.TryGetValue(team, out count);
                    this.matchesOfTeam[team] = count + 1;
                }
            }
        }

        // ---------------------------------------------------------------------
        // file
        // ---------------------------------------------------------------------

        /// <summary>
        /// Catches up on what could not be read or written before, e.g. because another program
        /// had opened the file; to be called now and then
        /// </summary>
        public void Save()
        {
            if (this.isLoaded && this.unsaved.Count == 0)
                return;

            try
            {
                if (!this.isLoaded)
                    this.Load();
                if (this.unsaved.Count > 0)
                    this.Append();
                this.error = null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.WriteLine("Tournament file: " + ex.Message);
                this.error = this.isLoaded ? Lang.Pair("TURNIERERGEBNISSE KÖNNEN NICHT GESPEICHERT WERDEN", "TOURNAMENT RESULTS CANNOT BE SAVED")
                                           : Lang.Pair("TURNIERDATEI KANN NICHT GELESEN WERDEN", "TOURNAMENT FILE CANNOT BE READ");
            }
        }

        private void Load()
        {
            var loaded = new List<MatchResult>();
            int unreadable = 0;
            if (File.Exists(this.path))
            {
                using (var stream = new FileStream(this.path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Trim().Length == 0 || line == Header)
                            continue;

                        MatchResult match = Parse(line);
                        if (match != null)
                            loaded.Add(match);
                        else
                            unreadable++;
                    }
                }
            }

            this.matches.InsertRange(0, loaded);   // before those played in the meantime
            this.unreadableLines = unreadable;
            this.countedRound = DateTime.MinValue;
            this.isLoaded = true;
        }

        private void Append()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this.path));
            using (var stream = new FileStream(this.path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
            {
                var text = new StringBuilder();
                if (stream.Length == 0)
                {
                    text.Append(Header).Append("\r\n");
                }
                else
                {
                    // after a power failure, the last line may be incomplete: do not continue it
                    stream.Seek(-1, SeekOrigin.End);
                    if (stream.ReadByte() != '\n')
                        text.Append("\r\n");
                }

                foreach (MatchResult match in this.unsaved)
                    text.Append(Format(match)).Append("\r\n");

                byte[] bytes = new UTF8Encoding(false).GetBytes(text.ToString());
                stream.Seek(0, SeekOrigin.End);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);   // to the disk, not only to the cache of the system
            }

            this.unsaved.Clear();
        }

        private static string Format(MatchResult match)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            return string.Join(";", match.Time.ToString("yyyy-MM-dd'T'HH:mm:sszzz", ci), match.Teams[0], match.Teams[1],
                               match.Score[0].ToString(ci), match.Score[1].ToString(ci));
        }

        /// <summary>
        /// Match in a line of the file, null if it cannot be read
        /// </summary>
        private static MatchResult Parse(string line)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            string[] fields = line.Split(';');
            var match = new MatchResult();
            if (fields.Length != 5
                || !DateTimeOffset.TryParse(fields[0], ci, DateTimeStyles.AssumeLocal, out match.Time)
                || !int.TryParse(fields[3], NumberStyles.Integer, ci, out match.Score[0])
                || !int.TryParse(fields[4], NumberStyles.Integer, ci, out match.Score[1]))
                return null;

            match.Teams[0] = fields[1].Trim();
            match.Teams[1] = fields[2].Trim();
            bool valid = match.Teams[0].Length > 0 && match.Teams[1].Length > 0 && match.Teams[0] != match.Teams[1] && match.Score[0] != match.Score[1];
            return valid ? match : null;
        }
    }
}
