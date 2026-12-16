//------------------------------------------------------------------------------
// After a game with spectators, the players have made room (see TeamSelectionPhase.Restart).
// Now people are asked in large letters whether they want to play:
//   1. the spectators, one after the other; whoever is meant lights up white a few times
//      together with the question. As long as spectators are being asked, only they may join.
//   2. when all of them have been asked and a place is still free, the players of the last
//      game: whether they want to play again for another team.
// It ends when both places are taken or nobody reacts.
//------------------------------------------------------------------------------

namespace Microsoft.Samples.Kinect.DiscreteGestureBasics
{
    using System;
    using System.Collections.Generic;
    using System.Windows;
    using System.Windows.Media;

    internal sealed class Invitation
    {
        private const long TurnMs = 6000;             // for each spectator, if there is another one to ask
        private const long LastTurnMs = 10000;        // for the last one, before the former players are asked
        private const long FormerPlayersMs = 15000;
        private const long SimulatedWaitMs = 4000;    // simulated players let the question be seen before they join
        private const int FlashCount = 3;
        private const double FlashSeconds = 0.8;      // each

        private static readonly string[] NextQuestions = { "... oder Du vielleicht?", "... oder etwa Du?", "... oder Du da?" };

        private const string AgainBoth = "Möchtet Ihr noch mal\nfür ein anderes Team\nantreten?\nDann hebt einen Arm.";
        private const string AgainOne = "Möchtest Du noch mal\nfür ein anderes Team\nantreten?\nDann hebe einen Arm.";

        private enum Stage { Off, Spectators, FormerPlayers }

        private readonly Random random = new Random();
        private readonly HashSet<ulong> formerPlayers = new HashSet<ulong>();
        private readonly HashSet<ulong> asked = new HashSet<ulong>();
        private readonly List<ulong> addressed = new List<ulong>();   // who is meant by the question
        private Stage stage = Stage.Off;
        private string question = "";
        private int nextQuestion;
        private long sinceMs;

        public bool IsActive
        {
            get { return this.stage != Stage.Off; }
        }

        /// <param name="players">TrackingIds of the players of the last game</param>
        public void Start(IEnumerable<ulong> players)
        {
            this.formerPlayers.Clear();
            this.formerPlayers.UnionWith(players);
            this.asked.Clear();
            this.addressed.Clear();
            this.nextQuestion = this.random.Next(NextQuestions.Length);
            this.stage = Stage.Spectators;
        }

        /// <summary>
        /// Whether somebody may become a player now: spectators come before the players of the last game
        /// </summary>
        public bool MayJoin(TrackedPerson person)
        {
            return this.stage != Stage.Spectators || (!person.IsSimulated && !this.formerPlayers.Contains(person.TrackingId));
        }

        /// <summary>
        /// Whether simulated players should raise their arm
        /// </summary>
        public bool MaySimulatedJoin(long nowMs)
        {
            return this.stage == Stage.Off || (this.stage == Stage.FormerPlayers && nowMs - this.sinceMs >= SimulatedWaitMs);
        }

        /// <summary>
        /// Decides who is asked, once per frame
        /// </summary>
        /// <param name="isSpectator">whether a person is a real one without a place</param>
        /// <param name="isPlayer">whether a TrackingId has got a place</param>
        public void Update(long nowMs, IList<TrackedPerson> people, int freePlaces, Func<TrackedPerson, bool> isSpectator, Func<ulong, bool> isPlayer)
        {
            if (this.stage == Stage.Off)
                return;

            if (freePlaces == 0)
            {
                this.stage = Stage.Off;
                return;
            }

            if (this.stage == Stage.Spectators)
            {
                TrackedPerson next = null;
                foreach (var person in people)
                {
                    if (next == null && isSpectator(person) && !this.formerPlayers.Contains(person.TrackingId) && !this.asked.Contains(person.TrackingId))
                        next = person;
                }

                // whoever has joined needs no more time
                if (this.addressed.TrueForAll(id => isPlayer(id)) || nowMs - this.sinceMs >= (next != null ? TurnMs : LastTurnMs))
                {
                    if (next != null)
                        this.AskSpectator(next.TrackingId, freePlaces, nowMs);
                    else
                        this.AskFormerPlayers(people, freePlaces, isPlayer, nowMs);
                }
            }
            else
            {
                if (freePlaces == 1)
                    this.question = AgainOne;

                bool waiting = false;
                foreach (var person in people)
                    waiting |= this.addressed.Contains(person.TrackingId) && !isPlayer(person.TrackingId);
                if (!waiting || nowMs - this.sinceMs >= FormerPlayersMs)
                    this.stage = Stage.Off;
            }
        }

        private void AskSpectator(ulong id, int freePlaces, long nowMs)
        {
            // "... or you?" only makes sense after somebody who did not want to
            if (this.asked.Count == 0 || freePlaces < 2)
                this.question = "Möchtest Du es\nauch mal versuchen?\nDann hebe einen Arm.";
            else
                this.question = NextQuestions[this.nextQuestion++ % NextQuestions.Length] + "\nDann hebe einen Arm.";

            this.asked.Add(id);
            this.addressed.Clear();
            this.addressed.Add(id);
            this.sinceMs = nowMs;
        }

        private void AskFormerPlayers(IList<TrackedPerson> people, int freePlaces, Func<ulong, bool> isPlayer, long nowMs)
        {
            this.addressed.Clear();
            foreach (var person in people)
            {
                if (this.formerPlayers.Contains(person.TrackingId) && !isPlayer(person.TrackingId))
                    this.addressed.Add(person.TrackingId);
            }

            this.question = this.addressed.Count > 1 && freePlaces > 1 ? AgainBoth : AgainOne;
            this.sinceMs = nowMs;
            this.stage = this.addressed.Count > 0 ? Stage.FormerPlayers : Stage.Off;
        }

        /// <summary>
        /// How much somebody lights up: 0 = not at all, 1 = brightest
        /// </summary>
        public double FlashOf(ulong trackingId, long nowMs)
        {
            return this.IsActive && this.addressed.Contains(trackingId) ? this.Flash(nowMs) : 0;
        }

        private double Flash(long nowMs)
        {
            double flashes = (nowMs - this.sinceMs) / 1000.0 / FlashSeconds;
            return flashes >= FlashCount ? 0 : Math.Pow(Math.Sin(flashes * Math.PI), 2);
        }

        /// <summary>
        /// Draws the question, in the grey of the spectators' wire frames, lit up together with them
        /// </summary>
        /// <param name="area">the text is centered in its width and begins at its top</param>
        /// <param name="large">over the whole screen, not only in the area of one player</param>
        public void Draw(DrawingContext dc, Rect area, bool large, long nowMs)
        {
            if (!this.IsActive || this.question.Length == 0)
                return;

            double size = !large ? 12 : this.question.Split('\n').Length > 3 ? 25 : 33;
            this.DrawQuestion(dc, area, size, Neon.Idle);

            // white on top, more or less visible: two fixed colors can be kept, a changing one could not (see Neon.Text)
            double flash = this.Flash(nowMs);
            if (flash > 0)
            {
                dc.PushOpacity(flash);
                this.DrawQuestion(dc, area, size, Neon.White);
                dc.Pop();
            }
        }

        private void DrawQuestion(DrawingContext dc, Rect area, double size, Color color)
        {
            var text = Neon.Text(this.question, Neon.Heading, size, color, area.Width, TextAlignment.Center);
            Neon.DrawText(dc, text, area.TopLeft, color);
        }
    }
}
