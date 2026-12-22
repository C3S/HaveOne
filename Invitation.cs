// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// After a game with spectators, the players have made room (see TeamSelectionPhase.Restart).
// Now people are asked whether they want to play, in a speech bubble at the head of whoever is
// meant (if Bubbles is set and the sensor sees the head), or else in large letters:
//   1. the spectators, one after the other; whoever is meant blinks white together with the
//      question, as long as it is asked. As long as spectators are being asked, only they may join.
//   2. when all of them have been asked and a place is still free, the players of the last
//      game: whether they want to play again for another team.
// It ends when both places are taken or nobody reacts.
//------------------------------------------------------------------------------

namespace HaveOne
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
        private const double FlashSeconds = 0.8;      // each

        /// <summary>
        /// Test: the question in a speech bubble at the head of whoever is meant, instead of large letters
        /// </summary>
        public const bool Bubbles = true;

        private const double BubbleWidth = 150;
        private const double BubblePadding = 7;
        private const double BubbleTextSize = 10;
        private const double HeadRadius = 24;         // largest one drawn for a head
        private const double BubbleGap = 38;          // between the middle of the head and the bubble, beside it
        private const double BubbleFollow = 0.25;     // part of the way to the head per frame, against jitter

        // German and English with the same number of lines, see Draw
        private static readonly string[] NextQuestions =
        {
            Lang.Pair("... oder Du vielleicht?\nDann hebe einen Arm.", "... or maybe you?\nThen raise an arm."),
            Lang.Pair("... oder etwa Du?\nDann hebe einen Arm.", "... or you, perhaps?\nThen raise an arm."),
            Lang.Pair("... oder Du da?\nDann hebe einen Arm.", "... or you there?\nThen raise an arm.")
        };

        private static readonly string FirstQuestion = Lang.Pair("Möchtest Du es\nauch mal versuchen?\nDann hebe einen Arm.",
                                                                 "Would you like\nto give it a try?\nThen raise an arm.");

        private static readonly string AgainBoth = Lang.Pair("Möchtet Ihr noch mal\nfür ein anderes Team\nantreten?\nDann hebt einen Arm.",
                                                             "Would you like\nto play again\nfor another team?\nThen raise an arm.");

        private static readonly string AgainOne = Lang.Pair("Möchtest Du noch mal\nfür ein anderes Team\nantreten?\nDann hebe einen Arm.",
                                                            "Would you like\nto play again\nfor another team?\nThen raise an arm.");

        private enum Stage { Off, Spectators, FormerPlayers }

        private readonly Random random = new Random();
        private readonly HashSet<ulong> formerPlayers = new HashSet<ulong>();
        private readonly HashSet<ulong> asked = new HashSet<ulong>();
        private readonly List<ulong> addressed = new List<ulong>();   // who is meant by the question
        private readonly Dictionary<ulong, Point> bubbles = new Dictionary<ulong, Point>();   // upper left corners, following the heads
        private readonly Dictionary<ulong, bool> bubbleRight = new Dictionary<ulong, bool>(); // whether the bubble is to the right of the head
        private Stage stage = Stage.Off;
        private string question = "";
        private int nextQuestion;
        private long sinceMs;

        public bool IsActive
        {
            get { return this.stage != Stage.Off; }
        }

        /// <summary>
        /// TrackingIds of those who are meant by the question
        /// </summary>
        public IList<ulong> Addressed
        {
            get { return this.IsActive ? this.addressed : new List<ulong>(); }
        }

        /// <param name="players">TrackingIds of the players of the last game</param>
        public void Start(IEnumerable<ulong> players)
        {
            this.formerPlayers.Clear();
            this.formerPlayers.UnionWith(players);
            this.asked.Clear();
            this.addressed.Clear();
            this.bubbles.Clear();
            this.bubbleRight.Clear();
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
                this.question = FirstQuestion;
            else
                this.question = NextQuestions[this.nextQuestion++ % NextQuestions.Length];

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
            return Math.Pow(Math.Sin(flashes * Math.PI), 2);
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

            double size = !large ? 12 : Lang.German(this.question).Split('\n').Length > 3 ? 25 : 33;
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

        /// <summary>
        /// Whether the question is shown in speech bubbles: if the head of at least one of those who are meant can be seen
        /// </summary>
        /// <param name="heads">positions of the heads on the screen</param>
        public bool UsesBubbles(IDictionary<ulong, Point> heads)
        {
            return Bubbles && this.IsActive && this.question.Length > 0 && this.addressed.Exists(heads.ContainsKey);
        }

        /// <summary>
        /// Draws the question in a speech bubble beside the head of each one who is meant, towards
        /// the middle of the screen if there is room, without covering the head; it follows the head
        /// </summary>
        /// <param name="heads">positions of the heads on the screen</param>
        /// <param name="screen">the bubbles stay inside</param>
        public void DrawBubbles(DrawingContext dc, IDictionary<ulong, Point> heads, Rect screen, long nowMs)
        {
            // everybody is asked on their own, also the two former players
            string text = this.question == AgainBoth ? AgainOne : this.question;
            double flash = this.Flash(nowMs);
            var grey = Neon.Text(text, Neon.Heading, BubbleTextSize, Neon.Idle, BubbleWidth - 2 * BubblePadding, TextAlignment.Center);
            var white = Neon.Text(text, Neon.Heading, BubbleTextSize, Neon.White, BubbleWidth - 2 * BubblePadding, TextAlignment.Center);
            double h = grey.Height + 2 * BubblePadding;

            foreach (ulong id in this.addressed)
            {
                Point head;
                if (!heads.TryGetValue(id, out head))
                    continue;

                // beside the head at its height: at first towards the middle of the screen, later on the
                // same side as long as there is room, so it does not jump over the head
                bool right;
                if (!this.bubbleRight.TryGetValue(id, out right))
                    right = head.X < screen.Left + screen.Width / 2;
                bool flip = right ? head.X + BubbleGap + BubbleWidth > screen.Right - 6 : head.X - BubbleGap - BubbleWidth < screen.Left + 6;
                if (flip)
                    right = !right;
                this.bubbleRight[id] = right;

                var goal = new Point(right ? head.X + BubbleGap : head.X - BubbleGap - BubbleWidth, head.Y - h / 2);
                goal = new Point(Math.Max(screen.Left + 6, Math.Min(screen.Right - 6 - BubbleWidth, goal.X)),
                                 Math.Max(screen.Top + 6, Math.Min(screen.Bottom - 36 - h, goal.Y)));
                Point at;
                at = this.bubbles.TryGetValue(id, out at) && !flip ? at + (goal - at) * BubbleFollow : goal;

                // smoothed, but never over the head
                double clear = HeadRadius + 6;
                at.X = right ? Math.Max(at.X, head.X + clear) : Math.Min(at.X, head.X - clear - BubbleWidth);
                this.bubbles[id] = at;

                var box = new Rect(at.X, at.Y, BubbleWidth, h);
                Geometry shape = Bubble(box, head, right);
                dc.DrawGeometry(Neon.Brush(Colors.Black, 230), null, shape);
                Neon.Stroke(dc, shape, Neon.Idle, 1);
                Neon.DrawText(dc, grey, new Point(box.X + BubblePadding, box.Y + BubblePadding), Neon.Idle);
                if (flash > 0)
                {
                    dc.PushOpacity(flash);
                    Neon.Stroke(dc, shape, Neon.White, 1);
                    Neon.DrawText(dc, white, new Point(box.X + BubblePadding, box.Y + BubblePadding), Neon.White);
                    dc.Pop();
                }
            }
        }

        /// <summary>
        /// Rounded box with a tail that points at the head
        /// </summary>
        /// <param name="right">the box is to the right of the head</param>
        private static Geometry Bubble(Rect box, Point head, bool right)
        {
            const double Corner = 8, TailHalf = 6;
            double edge = right ? box.Left : box.Right;
            double y = Math.Max(box.Top + Corner + TailHalf, Math.Min(box.Bottom - Corner - TailHalf, head.Y));
            Vector toHead = head - new Point(edge, y);
            Point tip = toHead.Length > HeadRadius + 6 ? head - toHead / toHead.Length * (HeadRadius + 2) : new Point(edge + (right ? -4 : 4), y);

            var tail = new StreamGeometry();
            using (StreamGeometryContext g = tail.Open())
            {
                g.BeginFigure(new Point(edge + (right ? 1 : -1), y - TailHalf), true, true);
                g.LineTo(tip, true, true);
                g.LineTo(new Point(edge + (right ? 1 : -1), y + TailHalf), true, true);
            }

            Geometry shape = new CombinedGeometry(GeometryCombineMode.Union, new RectangleGeometry(box, Corner, Corner), tail);
            shape.Freeze();
            return shape;
        }

        private void DrawQuestion(DrawingContext dc, Rect area, double size, Color color)
        {
            var text = Neon.Text(this.question, Neon.Heading, size, color, area.Width, TextAlignment.Center);
            Neon.DrawText(dc, text, area.TopLeft, color);
        }
    }
}
