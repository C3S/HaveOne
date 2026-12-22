// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
namespace HaveOne.Dmx
{
    /// <summary>Trockenlauf ohne Hardware: haelt nur den Puffer.</summary>
    public sealed class NullDmxOutput : IDmxOutput
    {
        private readonly byte[] universe = new byte[DmxUniverse.ChannelCount];
        private readonly object sync = new object();

        public string Description
        {
            get { return "Trockenlauf (keine Hardware)"; }
        }

        public string Status
        {
            get { return "Trockenlauf"; }
        }

        public void Set(int channel, byte value)
        {
            DmxUniverse.CheckChannel(channel);
            lock (this.sync)
            {
                this.universe[channel - 1] = value;
            }
        }

        public void Set(int firstChannel, byte[] values)
        {
            DmxUniverse.CheckChannel(firstChannel);
            DmxUniverse.CheckChannel(firstChannel + values.Length - 1);
            lock (this.sync)
            {
                System.Array.Copy(values, 0, this.universe, firstChannel - 1, values.Length);
            }
        }

        public byte Get(int channel)
        {
            DmxUniverse.CheckChannel(channel);
            lock (this.sync)
            {
                return this.universe[channel - 1];
            }
        }

        public void Clear()
        {
            lock (this.sync)
            {
                System.Array.Clear(this.universe, 0, this.universe.Length);
            }
        }

        public void Dispose()
        {
        }
    }
}
