// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// One assembly (organisation) of the habitat, as a draggable logo.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Windows;
    using System.Windows.Media;
    using System.Windows.Media.Imaging;
    using System.Xml.Linq;

    /// <summary>
    /// An assembly of the habitat: data from Assemblies.xml plus the state of its logo on screen
    /// </summary>
    internal sealed class HabitatAssembly
    {
        // --- data ---
        public string Id;
        public string Name;
        public string ShortName;
        public string Url;
        public string Info;               // German
        public string InfoEnglish;        // empty if there is none
        public BitmapImage Logo;

        // --- logo on screen (depth space coordinates) ---

        /// <summary>
        /// Center of the logo
        /// </summary>
        public Point Center;

        /// <summary>
        /// Current edge length of the (square) logo; eases towards TargetSize
        /// </summary>
        public double Size;

        public double TargetSize;

        /// <summary>
        /// Drift velocity while floating freely, units per second
        /// </summary>
        public Vector Velocity;

        /// <summary>
        /// Hand currently holding the logo, null if free
        /// </summary>
        public HandGrab GrabbedBy = null;

        /// <summary>
        /// Player (0, 1) who holds the logo or held it last; -1 once it floats in the middle again
        /// </summary>
        public int Holder = -1;

        /// <summary>
        /// Time (ms, phase clock) when the logo was last let go
        /// </summary>
        public long ReleasedMs = 0;

        /// <summary>
        /// Player (0 = left, 1 = right) who chose this assembly as team, -1 if not chosen
        /// </summary>
        public int SelectedBy = -1;

        /// <summary>
        /// Seconds the held logo has been resting on a selection zone
        /// </summary>
        public double DwellSeconds = 0;

        public bool IsSelected
        {
            get { return this.SelectedBy >= 0; }
        }

        /// <summary>
        /// Reads Assemblies.xml and the logos it references from the application resources
        /// </summary>
        public static List<HabitatAssembly> LoadAll()
        {
            var result = new List<HabitatAssembly>();
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assemblies.xml"));
            using (var stream = resource.Stream)
            {
                XDocument doc = XDocument.Load(stream);
                foreach (XElement e in doc.Root.Elements("assembly"))
                {
                    result.Add(new HabitatAssembly
                    {
                        Id = (string)e.Attribute("id"),
                        ShortName = (string)e.Attribute("short"),
                        Url = (string)e.Attribute("url") ?? "",
                        Name = ((string)e.Element("name") ?? "").Trim(),
                        Info = InfoIn(e, null),
                        InfoEnglish = InfoIn(e, "en"),
                        Logo = new BitmapImage(new Uri("pack://application:,,,/" + (string)e.Attribute("logo")))
                    });
                }
            }

            return result;
        }

        /// <summary>
        /// The info text in a language: lang="en" for English, no lang for German
        /// </summary>
        private static string InfoIn(XElement assembly, string lang)
        {
            foreach (XElement info in assembly.Elements("info"))
            {
                if ((string)info.Attribute("lang") == lang)
                    return info.Value.Trim();
            }

            return "";
        }
    }

    /// <summary>
    /// What the phase needs to know about a tracked body in one frame
    /// </summary>
    internal sealed class TrackedPerson
    {
        public ulong TrackingId;
        public double X;                  // horizontal position, depth space
        public Color Color;               // wire frame color; first choice for the player color
        public bool LeftArmUp;            // hand above the head
        public bool RightArmUp;
        public bool ArmsOut;              // both arms stretched out sideways
        public bool IsSimulated;          // test aid, see SimulatedPlayer
        public Point? Head;               // on the screen, null if the sensor does not see it
    }

    /// <summary>
    /// Grab state of one hand of one body
    /// </summary>
    internal sealed class HandGrab
    {
        public ulong TrackingId;
        public bool LeftHand;
        public HabitatAssembly Target = null;
        public Vector Offset;             // hand position minus logo center at grab start
        public long LastClosedMs;
        public int ReleaseCount = 0;
        public bool CatchingUp = false;   // logo is gliding back to the hand after a drop-out
        public long LastSeenMs;           // last frame in which this hand was tracked

        /// <summary>
        /// Set when the phase took the logo out of the hand (e.g. chosen as team while held):
        /// the hand has to open before it may grab again, so it does not pick the logo right up again
        /// </summary>
        public bool MustOpen = false;
    }
}
