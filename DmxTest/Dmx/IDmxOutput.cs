// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
using System;

namespace HaveOne.Dmx
{
    /// <summary>
    /// Ein DMX-Universum (512 Kanaele). Set/Get beschreiben nur einen Puffer;
    /// das Senden passiert in der Implementierung mit festem Takt.
    /// </summary>
    public interface IDmxOutput : IDisposable
    {
        /// <summary>Kurzbeschreibung, z. B. "Enttec Pro an COM5, 30 Hz".</summary>
        string Description { get; }

        /// <summary>Laufender Zustand fuer die Anzeige (gesendete Frames, Fehler).</summary>
        string Status { get; }

        /// <summary>Setzt einen Kanal. <paramref name="channel"/> ist 1-basiert (1..512).</summary>
        void Set(int channel, byte value);

        /// <summary>
        /// Setzt mehrere aufeinanderfolgende Kanaele auf einmal: Es wird kein Frame gesendet, in dem
        /// erst ein Teil davon neu ist (z. B. Pan grob neu, Pan fein noch alt).
        /// </summary>
        void Set(int firstChannel, byte[] values);

        /// <summary>Liest einen Kanal aus dem Puffer. 1-basiert (1..512).</summary>
        byte Get(int channel);

        /// <summary>Setzt alle Kanaele auf 0.</summary>
        void Clear();
    }

    public static class DmxUniverse
    {
        public const int ChannelCount = 512;

        internal static void CheckChannel(int channel)
        {
            if (channel < 1 || channel > ChannelCount)
            {
                throw new ArgumentOutOfRangeException("channel", channel, "DMX-Kanal muss zwischen 1 und 512 liegen.");
            }
        }
    }
}
