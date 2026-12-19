// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
using System;

namespace HaveOne.Dmx
{
    /// <summary>
    /// Wechselt die Farbe des Farbrads zufaellig in festem Takt, auf Wunsch auch
    /// die Helligkeit. Das Geraet selbst kann nur das Rad durchdrehen
    /// (Farbwechsel auto), keine Zufallsfarben.
    /// Update regelmaessig aus dem Steuer-Thread aufrufen (z. B. alle 20 ms).
    /// </summary>
    public sealed class RandomColorEffect
    {
        /// <summary>Tempi: Name und Zeit zwischen zwei Farbwechseln.</summary>
        public static readonly Tempo[] Tempos =
        {
            new Tempo("aus", TimeSpan.Zero),
            new Tempo("sehr langsam", TimeSpan.FromSeconds(8)),
            new Tempo("langsam", TimeSpan.FromSeconds(4)),
            new Tempo("mittel", TimeSpan.FromSeconds(2)),
            new Tempo("schnell", TimeSpan.FromSeconds(1)),
            new Tempo("sehr schnell", TimeSpan.FromSeconds(0.5)),
        };

        private readonly MovingHead head;
        private readonly Random random = new Random();
        private readonly NamedValue[] candidates;
        private int tempo;
        private int current = -1;
        private int currentDimmer = -1;
        private bool randomDimmer;
        private byte[] dimmerLevels;
        private DateTime next;

        /// <summary>Zufall ueber die reinen Farben (Rot bis Pink), ohne Weiss und Mischfarben.</summary>
        public RandomColorEffect(MovingHead head)
            : this(head, PureColors())
        {
        }

        public RandomColorEffect(MovingHead head, NamedValue[] candidates)
        {
            if (head == null)
            {
                throw new ArgumentNullException("head");
            }

            if (candidates == null || candidates.Length < 2)
            {
                throw new ArgumentException("Mindestens zwei Farben noetig.", "candidates");
            }

            this.head = head;
            this.candidates = candidates;
        }

        /// <summary>Index in <see cref="Tempos"/>, 0 = aus.</summary>
        public int TempoIndex
        {
            get
            {
                return this.tempo;
            }

            set
            {
                int n = Tempos.Length;
                this.tempo = ((value % n) + n) % n;
                if (this.tempo == 0)
                {
                    // Ohne Takt gibt es auch keine Zufallshelligkeit.
                    this.randomDimmer = false;
                }

                // Beim Einschalten oder Tempowechsel sofort eine neue Farbe.
                this.next = DateTime.MinValue;
            }
        }

        public bool IsActive
        {
            get { return this.tempo != 0; }
        }

        public string TempoName
        {
            get { return Tempos[this.tempo].Name; }
        }

        /// <summary>Zuletzt gesetzte Farbe, null vor dem ersten Wechsel.</summary>
        public NamedValue CurrentColor
        {
            get { return this.current < 0 ? null : this.candidates[this.current]; }
        }

        /// <summary>
        /// Helligkeitsstufen fuer <see cref="RandomDimmer"/> (Dimmerwerte), mindestens zwei.
        /// </summary>
        public byte[] DimmerLevels
        {
            get
            {
                return this.dimmerLevels;
            }

            set
            {
                if (value != null && value.Length < 2)
                {
                    throw new ArgumentException("Mindestens zwei Helligkeitsstufen noetig.", "value");
                }

                this.dimmerLevels = value;
                this.currentDimmer = -1;
            }
        }

        /// <summary>
        /// Mit jeder neuen Farbe auch eine zufaellige Stufe aus <see cref="DimmerLevels"/> waehlen.
        /// Den Dimmer setzt der Aufrufer (<see cref="CurrentDimmer"/>), damit ein Blackout Vorrang behaelt.
        /// </summary>
        public bool RandomDimmer
        {
            get
            {
                return this.randomDimmer;
            }

            set
            {
                if (value && this.dimmerLevels == null)
                {
                    throw new InvalidOperationException("Erst DimmerLevels setzen.");
                }

                if (value && !this.randomDimmer)
                {
                    // Beim Einschalten sofort wechseln.
                    this.next = DateTime.MinValue;
                }

                this.randomDimmer = value;
            }
        }

        /// <summary>Zuletzt gewaehlter Dimmerwert, -1 vor dem ersten Wechsel mit RandomDimmer.</summary>
        public int CurrentDimmer
        {
            get { return this.currentDimmer < 0 ? -1 : this.dimmerLevels[this.currentDimmer]; }
        }

        /// <summary>
        /// Setzt bei Bedarf eine neue Farbe und waehlt eine neue Helligkeit.
        /// true, wenn gewechselt wurde.
        /// </summary>
        public bool Update(DateTime now)
        {
            if (!this.IsActive || now < this.next)
            {
                return false;
            }

            this.current = this.NextIndex(this.candidates.Length, this.current);
            this.head.SetColor(this.candidates[this.current].Value);
            if (this.randomDimmer)
            {
                this.currentDimmer = this.NextIndex(this.dimmerLevels.Length, this.currentDimmer);
            }

            this.next = now + Tempos[this.tempo].Interval;
            return true;
        }

        /// <summary>Zufallsindex 0..count-1, nie zweimal hintereinander derselbe.</summary>
        private int NextIndex(int count, int last)
        {
            if (last < 0)
            {
                return this.random.Next(count);
            }

            int i = this.random.Next(count - 1);
            return i >= last ? i + 1 : i;
        }

        private static NamedValue[] PureColors()
        {
            // MovingHead.Colors: 0 = Weiss, 1..7 = Rot bis Pink, danach Mischfarben und Auto.
            var colors = new NamedValue[7];
            Array.Copy(MovingHead.Colors, 1, colors, 0, colors.Length);
            return colors;
        }

        public sealed class Tempo
        {
            public Tempo(string name, TimeSpan interval)
            {
                this.Name = name;
                this.Interval = interval;
            }

            public string Name { get; private set; }

            public TimeSpan Interval { get; private set; }
        }
    }
}
