// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Settings of the moving head: spot.xml in the folder of the tournament. The attributes may be
// edited by hand while the app is not running; the elements "points" and "calibration" are written by
// the calibration (F12): the points at once, whenever one is stored or removed, so that the next
// calibration goes on with them, the calibration itself when it has been successful. Without the file everything has its default and the lamp stays dark.
//
//   port       : "auto" = the first USB interface with an FTDI chip, "off" = none, or e.g. "COM5"
//   address    : DMX start address
//   channels   : 11 or 9, as set in the menu of the fixture
//   mount      : "standing" or "hanging"; which way is up for the arms during the calibration (key H there)
//   brightness : 0 to 1, for everything
//   lead       : seconds the ball's shadow is ahead, because the motors are late
//   marker     : the own place in red, meters to the right of the sensor (looking at it) and away from it
//   invitation : gobo (0 = open, 1 to 7) that shakes at the feet of whoever is asked to play
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Windows.Media.Media3D;
    using System.Xml.Linq;

    internal sealed class SpotSettings
    {
        private readonly string path;

        private SpotSettings(string path)
        {
            this.path = path;
            this.Points = new List<SpotPoint>();
            this.PointsUp = new Vector3D(0, 1, 0);
        }

        public string Port = "auto";
        public int Address = 1;
        public int Channels = 11;
        public bool Standing = true;
        public double Brightness = 1;
        public double Lead = 0.12;
        public double MarkerRight = 0;
        public double MarkerBack = 1.2;
        public int InvitationGobo = 1;

        /// <summary>
        /// Null until the lamp has been calibrated
        /// </summary>
        public SpotModel Model { get; private set; }

        public Floor Floor { get; private set; }

        /// <summary>
        /// Points of the calibration that have been stored so far, also if there are too few of them yet
        /// </summary>
        public IList<SpotPoint> Points { get; private set; }

        /// <summary>
        /// Upward direction that belongs to the points
        /// </summary>
        public Vector3D PointsUp { get; private set; }

        /// <summary>
        /// What is wrong with the file, null if nothing is
        /// </summary>
        public string Problem { get; private set; }

        public static SpotSettings Load(string path)
        {
            var settings = new SpotSettings(path);
            try
            {
                if (File.Exists(path))
                    settings.Read(XDocument.Load(path).Root);
            }
            catch (Exception ex)
            {
                // defaults, but dark and without touching any port: nobody knows what was meant
                settings = new SpotSettings(path) { Port = "off", Problem = "spot.xml: " + ex.Message };
            }

            return settings;
        }

        private void Read(XElement root)
        {
            this.Port = (string)root.Attribute("port") ?? this.Port;
            this.Address = (int?)root.Attribute("address") ?? this.Address;
            this.Channels = (int?)root.Attribute("channels") ?? this.Channels;
            this.Brightness = Between((double?)root.Attribute("brightness") ?? this.Brightness, 0, 1, "brightness");
            this.Lead = Between((double?)root.Attribute("lead") ?? this.Lead, 0, 1, "lead");
            string mount = (string)root.Attribute("mount") ?? "standing";
            if (mount != "standing" && mount != "hanging")
                throw new FormatException("mount has to be standing or hanging.");
            this.Standing = mount == "standing";
            if (this.Channels != 9 && this.Channels != 11)
                throw new FormatException("channels has to be 9 or 11.");
            Between(this.Address, 1, 512 - this.Channels + 1, "address");

            XElement marker = root.Element("marker");
            if (marker != null)
            {
                this.MarkerRight = (double)marker.Attribute("right");
                this.MarkerBack = (double)marker.Attribute("back");
            }

            XElement invitation = root.Element("invitation");
            if (invitation != null)
                this.InvitationGobo = (int)Between((int)invitation.Attribute("gobo"), 0, Dmx.MovingHead.GoboCount, "gobo");

            XElement calibration = root.Element("calibration");
            if (calibration != null)
            {
                double[] floor = Numbers(calibration, "floor", 4);
                this.Floor = new Floor(new Vector3D(floor[0], floor[1], floor[2]), floor[3]);
                this.Model = SpotModel.FromNumbers(Numbers(calibration, "lamp", 9), (bool)calibration.Attribute("mirrored"));
            }

            // at first, the points were in the calibration
            XElement points = root.Element("points") ?? calibration;
            if (points == null)
                return;
            if (points.Attribute("up") != null)
            {
                double[] up = Numbers(points, "up", 3);
                this.PointsUp = new Vector3D(up[0], up[1], up[2]);
            }
            else if (this.Floor != null)
            {
                this.PointsUp = this.Floor.Up;
            }

            foreach (XElement point in points.Elements("point"))
            {
                double[] position = Numbers(point, "position", 3), motors = Numbers(point, "motors", 2);
                this.Points.Add(new SpotPoint
                {
                    Position = new Point3D(position[0], position[1], position[2]),
                    Motors = new PanTilt(Between(motors[0], 0, 1, "motors"), Between(motors[1], 0, 1, "motors"))
                });
            }
        }

        /// <summary>
        /// Takes over a new calibration and writes it into the file
        /// </summary>
        /// <returns>false if it could not be written, see Problem; the calibration is used nevertheless</returns>
        public bool SaveCalibration(SpotModel model, Floor floor)
        {
            this.Model = model;
            this.Floor = floor;
            return this.Write(new XElement("calibration",
                new XAttribute("date", DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
                new XAttribute("floor", Text(floor.Up.X, floor.Up.Y, floor.Up.Z, floor.Level)),
                new XAttribute("lamp", Text(model.ToNumbers())),
                new XAttribute("mirrored", model.IsMirrored)));
        }

        /// <summary>
        /// Writes the points into the file, for the next calibration
        /// </summary>
        /// <param name="up">upward direction that belongs to them</param>
        /// <returns>false if they could not be written, see Problem</returns>
        public bool SavePoints(IList<SpotPoint> points, Vector3D up)
        {
            this.Points = new List<SpotPoint>(points);
            this.PointsUp = up;
            var all = new XElement("points", new XAttribute("up", Text(up.X, up.Y, up.Z)));
            foreach (SpotPoint point in points)
            {
                all.Add(new XElement("point",
                    new XAttribute("position", Text(point.Position.X, point.Position.Y, point.Position.Z)),
                    new XAttribute("motors", Text(point.Motors.Pan, point.Motors.Tilt))));
            }

            return this.Write(all);
        }

        /// <summary>
        /// Replaces an element of the file; whatever else is in it stays as it is
        /// </summary>
        private bool Write(XElement element)
        {
            this.Problem = null;
            try
            {
                XDocument document = null;
                if (File.Exists(this.path))
                {
                    try
                    {
                        document = XDocument.Load(this.path);
                    }
                    catch (System.Xml.XmlException)
                    {
                        File.Copy(this.path, this.path + ".bak", true);   // somebody has written something into it
                    }
                }

                if (document == null)
                {
                    document = new XDocument(new XElement("spot",
                        new XAttribute("port", this.Port == "off" ? "auto" : this.Port),
                        new XAttribute("address", this.Address),
                        new XAttribute("channels", this.Channels),
                        new XAttribute("brightness", this.Brightness),
                        new XAttribute("lead", this.Lead),
                        new XElement("marker", new XAttribute("right", this.MarkerRight), new XAttribute("back", this.MarkerBack)),
                        new XElement("invitation", new XAttribute("gobo", this.InvitationGobo))));
                }

                document.Root.SetAttributeValue("mount", this.Standing ? "standing" : "hanging");
                document.Root.Elements(element.Name).Remove();
                document.Root.Add(element);

                Directory.CreateDirectory(Path.GetDirectoryName(this.path));
                string temporary = this.path + ".new";
                document.Save(temporary);
                if (File.Exists(this.path))
                    File.Replace(temporary, this.path, null);
                else
                    File.Move(temporary, this.path);
                return true;
            }
            catch (Exception ex)
            {
                this.Problem = "spot.xml: " + ex.Message;
                return false;
            }
        }

        private static double Between(double value, double min, double max, string name)
        {
            if (!(value >= min && value <= max))
                throw new FormatException(string.Format(CultureInfo.InvariantCulture, "{0} has to be between {1} and {2}.", name, min, max));
            return value;
        }

        private static string Text(params double[] numbers)
        {
            return string.Join(" ", Array.ConvertAll(numbers, n => n.ToString("R", CultureInfo.InvariantCulture)));
        }

        private static double[] Numbers(XElement e, string attribute, int count)
        {
            string[] parts = ((string)e.Attribute(attribute) ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != count)
                throw new FormatException(attribute + " has to have " + count + " numbers.");
            return Array.ConvertAll(parts, s => double.Parse(s, CultureInfo.InvariantCulture));
        }
    }
}
