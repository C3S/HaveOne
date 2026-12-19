// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// <summary>
// Stand-in for Microsoft.Kinect.dll of the Kinect for Windows SDK 2.0, for the demo
// build (see Demo\README.md). The real assembly is mixed mode (C++/CLI) and loads
// only on the .NET Framework, which would tie the demo to a Wine prefix with .NET
// Framework 4.8 in it. This one is plain managed code and contains no Microsoft
// binaries, so the demo may be handed out as it is.
//
// It offers only what HaveOne touches, and it answers like a Windows PC without a
// sensor: the sensor is never available, no body frame ever arrives, and the
// coordinate mapper returns -Infinity, so the app falls back to the approximated
// lens in Scene.ToDepth. There is no sensor support here: a build with
// this assembly stays in the mode for simulated players (F1/F2) for ever.
// </summary>
//------------------------------------------------------------------------------

namespace Microsoft.Kinect
{
    using System;
    using System.Collections.Generic;

    /// <summary> The 25 joints a Kinect v2 tracks </summary>
    public enum JointType
    {
        SpineBase = 0,
        SpineMid = 1,
        Neck = 2,
        Head = 3,
        ShoulderLeft = 4,
        ElbowLeft = 5,
        WristLeft = 6,
        HandLeft = 7,
        ShoulderRight = 8,
        ElbowRight = 9,
        WristRight = 10,
        HandRight = 11,
        HipLeft = 12,
        KneeLeft = 13,
        AnkleLeft = 14,
        FootLeft = 15,
        HipRight = 16,
        KneeRight = 17,
        AnkleRight = 18,
        FootRight = 19,
        SpineShoulder = 20,
        HandTipLeft = 21,
        ThumbLeft = 22,
        HandTipRight = 23,
        ThumbRight = 24
    }

    /// <summary> State of a hand: open, a fist, or the "lasso" of two fingers </summary>
    public enum HandState
    {
        Unknown = 0,
        NotTracked = 1,
        Open = 2,
        Closed = 3,
        Lasso = 4
    }

    /// <summary> How well a joint is seen </summary>
    public enum TrackingState
    {
        NotTracked = 0,
        Inferred = 1,
        Tracked = 2
    }

    /// <summary> How sure the sensor is about the state of a hand </summary>
    public enum TrackingConfidence
    {
        Low = 0,
        High = 1
    }

    /// <summary> The edges of the picture a body is cut off at </summary>
    [Flags]
    public enum FrameEdges
    {
        None = 0,
        Right = 1,
        Left = 2,
        Top = 4,
        Bottom = 8
    }

    /// <summary> A point in camera space, in meters </summary>
    public struct CameraSpacePoint
    {
        public float X;
        public float Y;
        public float Z;
    }

    /// <summary> A point in the picture of the depth camera, in pixels </summary>
    public struct DepthSpacePoint
    {
        public float X;
        public float Y;
    }

    /// <summary> A plane or a quaternion; HaveOne uses it as the floor plane </summary>
    public struct Vector4
    {
        public float X;
        public float Y;
        public float Z;
        public float W;
    }

    /// <summary> One joint of a body </summary>
    public struct Joint
    {
        public JointType JointType;
        public CameraSpacePoint Position;
        public TrackingState TrackingState;
    }

    /// <summary> A tracked person. Without a sensor none is ever handed out. </summary>
    public sealed class Body
    {
        internal Body()
        {
            this.Joints = new Dictionary<JointType, Joint>();
        }

        public bool IsTracked { get; internal set; }

        public ulong TrackingId { get; internal set; }

        public FrameEdges ClippedEdges { get; internal set; }

        public IReadOnlyDictionary<JointType, Joint> Joints { get; internal set; }

        public HandState HandLeftState { get; internal set; }

        public HandState HandRightState { get; internal set; }

        public TrackingConfidence HandLeftConfidence { get; internal set; }

        public TrackingConfidence HandRightConfidence { get; internal set; }
    }

    /// <summary> Size and lens of the picture of a source </summary>
    public sealed class FrameDescription
    {
        internal FrameDescription(int width, int height)
        {
            this.Width = width;
            this.Height = height;
        }

        public int Width { get; private set; }

        public int Height { get; private set; }
    }

    /// <summary>
    /// Maps between camera space and the picture of the sensor. The real one knows the lens of
    /// the connected sensor and returns -Infinity without one; this one always does.
    /// </summary>
    public sealed class CoordinateMapper
    {
        internal CoordinateMapper()
        {
        }

        public DepthSpacePoint MapCameraPointToDepthSpace(CameraSpacePoint cameraPoint)
        {
            return new DepthSpacePoint { X = float.NegativeInfinity, Y = float.NegativeInfinity };
        }
    }

    /// <summary> One frame with the bodies; never handed out without a sensor </summary>
    public sealed class BodyFrame : IDisposable
    {
        internal BodyFrame()
        {
        }

        public int BodyCount { get; internal set; }

        public Vector4 FloorClipPlane { get; internal set; }

        public void GetAndRefreshBodyData(IList<Body> bodies)
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary> Hands out the frame of an event; without a sensor there is none </summary>
    public sealed class BodyFrameReference
    {
        internal BodyFrameReference()
        {
        }

        public BodyFrame AcquireFrame()
        {
            return null;
        }
    }

    /// <summary> Arguments of BodyFrameReader.FrameArrived </summary>
    public sealed class BodyFrameArrivedEventArgs : EventArgs
    {
        internal BodyFrameArrivedEventArgs()
        {
            this.FrameReference = new BodyFrameReference();
        }

        public BodyFrameReference FrameReference { get; private set; }
    }

    /// <summary> Reader for body frames. Without a sensor it never raises FrameArrived. </summary>
    public sealed class BodyFrameReader : IDisposable
    {
        // never raised without a sensor, which is the point of this assembly
#pragma warning disable 67
        public event EventHandler<BodyFrameArrivedEventArgs> FrameArrived;
#pragma warning restore 67

        internal BodyFrameReader(BodyFrameSource source)
        {
            this.BodyFrameSource = source;
        }

        public BodyFrameSource BodyFrameSource { get; private set; }

        public bool IsPaused { get; set; }

        public void Dispose()
        {
        }
    }

    /// <summary> The source of the body frames of a sensor </summary>
    public sealed class BodyFrameSource
    {
        internal BodyFrameSource(KinectSensor sensor)
        {
            this.KinectSensor = sensor;
        }

        /// <summary> A Kinect v2 tracks up to 6 people </summary>
        public int BodyCount
        {
            get { return 6; }
        }

        public bool IsActive
        {
            get { return false; }
        }

        public KinectSensor KinectSensor { get; private set; }

        public BodyFrameReader OpenReader()
        {
            return new BodyFrameReader(this);
        }
    }

    /// <summary> The source of the depth pictures; HaveOne only asks for their size </summary>
    public sealed class DepthFrameSource
    {
        /// <summary> The depth camera of a Kinect v2 </summary>
        private static readonly FrameDescription Description = new FrameDescription(512, 424);

        internal DepthFrameSource(KinectSensor sensor)
        {
            this.KinectSensor = sensor;
        }

        public FrameDescription FrameDescription
        {
            get { return Description; }
        }

        public bool IsActive
        {
            get { return false; }
        }

        public KinectSensor KinectSensor { get; private set; }
    }

    /// <summary> Arguments of KinectSensor.IsAvailableChanged </summary>
    public sealed class IsAvailableChangedEventArgs : EventArgs
    {
        internal IsAvailableChangedEventArgs(bool isAvailable)
        {
            this.IsAvailable = isAvailable;
        }

        public bool IsAvailable { get; private set; }
    }

    /// <summary> A Kinect v2 that is never there </summary>
    public sealed class KinectSensor
    {
        /// <summary> There is only one sensor, as in the SDK </summary>
        private static readonly KinectSensor Default = new KinectSensor();

        // the sensor never becomes available, so this never fires
#pragma warning disable 67
        public event EventHandler<IsAvailableChangedEventArgs> IsAvailableChanged;
#pragma warning restore 67

        private KinectSensor()
        {
            this.BodyFrameSource = new BodyFrameSource(this);
            this.DepthFrameSource = new DepthFrameSource(this);
            this.CoordinateMapper = new CoordinateMapper();
        }

        public static KinectSensor GetDefault()
        {
            return Default;
        }

        public bool IsAvailable
        {
            get { return false; }
        }

        public bool IsOpen { get; private set; }

        public BodyFrameSource BodyFrameSource { get; private set; }

        public DepthFrameSource DepthFrameSource { get; private set; }

        public CoordinateMapper CoordinateMapper { get; private set; }

        public string UniqueKinectId
        {
            get { return string.Empty; }
        }

        public void Open()
        {
            this.IsOpen = true;
        }

        public void Close()
        {
            this.IsOpen = false;
        }
    }
}
