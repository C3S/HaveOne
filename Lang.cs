// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// German and English: the congress is bilingual, so is the installation.
//
// A text in both languages is one string with both parts, made with Lang.Pair (or Lang.SlowPair
// for longer texts, such as the info of a team). Neon.Text lays out both parts, Neon.DrawText
// fades from one to the other: all texts on the screen change their language at the same time,
// every ShortMs (SlowMs for longer ones). The height of such a text is that of the higher part,
// so that the layout does not jump. Lang.Concat joins texts part by part; plain strings, such as
// numbers, are the same in both languages. Long texts that are read for a while, like the guide
// and the privacy statement, are shown in both languages side by side instead (see InfoPages).
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Diagnostics;
    using System.Text;

    internal static class Lang
    {
        /// <summary> Each language is shown this long, for short texts </summary>
        public const long ShortMs = 6000;

        /// <summary> The same for longer texts, which take more time to read </summary>
        public const long SlowMs = 15000;

        /// <summary> Fading from one language to the other </summary>
        public const long FadeMs = 700;

        internal const char Separator = '\u001F';
        internal const char SlowSeparator = '\u001E';

        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        /// <summary>
        /// A text in German and English, for short texts
        /// </summary>
        public static string Pair(string de, string en)
        {
            return de + Separator + en;
        }

        /// <summary>
        /// A text in German and English that changes its language less often
        /// </summary>
        public static string SlowPair(string de, string en)
        {
            return de + SlowSeparator + en;
        }

        /// <summary>
        /// Joins texts part by part; plain strings belong to both languages. The result is a pair
        /// as soon as one of the texts is one (a slow one if one of them is slow).
        /// </summary>
        public static string Concat(params object[] parts)
        {
            var de = new StringBuilder();
            var en = new StringBuilder();
            bool pair = false, slow = false;
            foreach (object part in parts)
            {
                string s = Convert.ToString(part, System.Globalization.CultureInfo.InvariantCulture) ?? "";
                pair |= IsPair(s);
                slow |= s.IndexOf(SlowSeparator) >= 0;
                de.Append(German(s));
                en.Append(English(s));
            }

            if (!pair)
                return de.ToString();
            return slow ? SlowPair(de.ToString(), en.ToString()) : Pair(de.ToString(), en.ToString());
        }

        public static bool IsPair(string s)
        {
            return s != null && (s.IndexOf(Separator) >= 0 || s.IndexOf(SlowSeparator) >= 0);
        }

        public static bool IsSlow(string s)
        {
            return s != null && s.IndexOf(SlowSeparator) >= 0;
        }

        /// <summary>
        /// The German part of a text; a plain string as it is
        /// </summary>
        public static string German(string s)
        {
            int i = SeparatorAt(s);
            return i < 0 ? s : s.Substring(0, i);
        }

        /// <summary>
        /// The English part of a text; a plain string as it is
        /// </summary>
        public static string English(string s)
        {
            int i = SeparatorAt(s);
            return i < 0 ? s : s.Substring(i + 1);
        }

        /// <summary>
        /// How far a text has faded to English: 0 = German, 1 = English, in between while it fades
        /// </summary>
        public static double EnglishPart(bool slow)
        {
            long period = slow ? SlowMs : ShortMs;
            long t = Clock.ElapsedMilliseconds % (2 * period);

            // German from 0 to period, English from period on; the fade ends at the change
            if (t < period - FadeMs)
                return 0;
            if (t < period)
                return Smooth((t - (period - FadeMs)) / (double)FadeMs);
            if (t < 2 * period - FadeMs)
                return 1;
            return 1 - Smooth((t - (2 * period - FadeMs)) / (double)FadeMs);
        }

        private static double Smooth(double x)
        {
            return x * x * (3 - 2 * x);
        }

        private static int SeparatorAt(string s)
        {
            if (s == null)
                return -1;
            int i = s.IndexOf(Separator);
            return i >= 0 ? i : s.IndexOf(SlowSeparator);
        }
    }
}
