using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using vatsys;
using DrawingPoint = System.Drawing.Point;
using SharpDxVector2 = SharpDX.Vector2;

namespace VatSys.SkyLineAssignmentsPlugin
{
    internal sealed class AssignmentAsdHook : NativeWindow, IDisposable
    {
        private const int WmMouseMove = 0x0200;
        private const int WmLButtonDown = 0x0201;
        private const int WmLButtonUp = 0x0202;
        private const int WmRButtonDown = 0x0204;
        private const int WmRButtonUp = 0x0205;
        private const int MkLButton = 0x0001;
        private const double MinCurvedLeaderPixels = 45.0;
        private const double FullCurvedLeaderPixels = 220.0;
        private const double MinTurnAngleDegrees = 1.0;
        private const double MinTurnLeadPixels = 10.0;
        private const double MaxTurnLeadPixels = 34.0;
        private const double MinRolloutPixels = 6.0;
        private const int CurveSampleCount = 28;
        private const double MinPredictionGroundSpeedKnots = 30.0;
        private const double PilotReactionSeconds = 5.0;
        private const double MaxBankDegrees = 25.0;
        private const int TurnArcSampleCount = 32;

        private readonly Control control;
        private readonly Action<IntPtr> removeHook;
        private readonly AssignmentController assignments;
        private readonly MethodInfo getRenderParamsMethod;
        private readonly MethodInfo convertScreenToLlMethod;
        private readonly MethodInfo convertLlToScreenMethod;
        private readonly MethodInfo getScreenLocationMethod;
        private readonly IntPtr assignedHandle;
        private HeadingLeaderOverlay leaderOverlay;
        private bool headingLineActive;

        public AssignmentAsdHook(Control control, Action<IntPtr> removeHook, AssignmentController assignments)
        {
            this.control = control ?? throw new ArgumentNullException(nameof(control));
            this.removeHook = removeHook ?? throw new ArgumentNullException(nameof(removeHook));
            this.assignments = assignments ?? throw new ArgumentNullException(nameof(assignments));

            Type asdType = control.GetType();
            getRenderParamsMethod = GetMethod(asdType, "GetRenderParams", BindingFlags.Instance | BindingFlags.NonPublic);
            convertScreenToLlMethod = GetMethod(asdType, "ConvertScreenToLL", BindingFlags.Instance | BindingFlags.Public);
            convertLlToScreenMethod = GetMethod(asdType, "ConvertLLToScreen", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, new[] { typeof(Coordinate), getRenderParamsMethod.ReturnType });
            getScreenLocationMethod = GetMethod(asdType, "GetScreenLocation", BindingFlags.Instance | BindingFlags.Public, new[] { typeof(Track), typeof(bool) });

            assignedHandle = control.Handle;
            AssignHandle(assignedHandle);
            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("AssignmentAsdHook created handle=" + assignedHandle);
            }
            control.MouseDown += Control_MouseDown;
            control.MouseMove += Control_MouseMove;
            control.MouseUp += Control_MouseUp;
            control.HandleDestroyed += Control_HandleDestroyed;
            control.Disposed += Control_Disposed;
        }

        public void Dispose()
        {
            control.MouseDown -= Control_MouseDown;
            control.MouseMove -= Control_MouseMove;
            control.MouseUp -= Control_MouseUp;
            control.HandleDestroyed -= Control_HandleDestroyed;
            control.Disposed -= Control_Disposed;
            ClearLeaderLine();
            leaderOverlay?.Dispose();
            leaderOverlay = null;
            ReleaseHandle();
        }

        public void RefreshDisplay()
        {
            if (control.IsDisposed || !control.IsHandleCreated)
            {
                return;
            }

            try
            {
                control.Invalidate();
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin refresh failed: " + ex);
            }
        }

        protected override void WndProc(ref Message m)
        {
            try
            {
                switch (m.Msg)
                {
                    case WmLButtonDown:
                        if (PluginLog.DebugEnabled)
                        {
                            PluginLog.Write("WndProc LButtonDown " + GetClientPoint(m.LParam));
                        }
                        if (assignments.TryBeginHeadingDrag(control, GetClientPoint(m.LParam)))
                        {
                            BeginLeaderLine(GetClientPoint(m.LParam));
                            return;
                        }

                        if (assignments.TryBeginSpeedClick(control, GetClientPoint(m.LParam)))
                        {
                            return;
                        }

                        break;

                    case WmLButtonUp:
                        if (PluginLog.DebugEnabled)
                        {
                            PluginLog.Write("WndProc LButtonUp " + GetClientPoint(m.LParam));
                        }
                        ClearLeaderLine();
                        if (assignments.EndHeadingDrag(
                            GetClientPoint(m.LParam),
                            point => ConvertScreenToCoordinate(point, GetRenderParams()),
                            ForwardLeftClick))
                        {
                            return;
                        }

                        if (assignments.EndSpeedClick(GetClientPoint(m.LParam)))
                        {
                            return;
                        }

                        break;

                    case WmMouseMove:
                        if (assignments.HandleHeadingDrag(m.WParam, GetClientPoint(m.LParam)))
                        {
                            UpdateLeaderLine(GetClientPoint(m.LParam));
                            return;
                        }

                        break;

                    case WmRButtonDown:
                        if (PluginLog.DebugEnabled)
                        {
                            PluginLog.Write("WndProc RButtonDown " + GetClientPoint(m.LParam));
                        }
                        if (assignments.TryClearHeading(control, GetClientPoint(m.LParam)))
                        {
                            return;
                        }

                        if (assignments.TryBeginSpeedClick(control, GetClientPoint(m.LParam)))
                        {
                            return;
                        }

                        break;

                    case WmRButtonUp:
                        if (assignments.EndSpeedClick(GetClientPoint(m.LParam)))
                        {
                            return;
                        }

                        break;
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin input hook failed: " + ex);
            }

            base.WndProc(ref m);
        }

        private void Control_MouseDown(object sender, MouseEventArgs e)
        {
            try
            {
                if (e.Button == MouseButtons.Left)
                {
                    if (PluginLog.DebugEnabled)
                    {
                        PluginLog.Write("MouseDown left " + e.Location);
                    }
                    if (assignments.TryBeginHeadingDrag(control, e.Location))
                    {
                        BeginLeaderLine(e.Location);
                        return;
                    }

                    if (assignments.TryBeginSpeedClick(control, e.Location))
                    {
                        return;
                    }
                }
                else if (e.Button == MouseButtons.Right)
                {
                    if (PluginLog.DebugEnabled)
                    {
                        PluginLog.Write("MouseDown right " + e.Location);
                    }
                    if (assignments.TryClearHeading(control, e.Location) || assignments.TryBeginSpeedClick(control, e.Location))
                    {
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin mouse down hook failed: " + ex);
            }
        }

        private void Control_MouseMove(object sender, MouseEventArgs e)
        {
            try
            {
                if (assignments.HandleHeadingDrag(new IntPtr(e.Button == MouseButtons.Left ? MkLButton : 0), e.Location))
                {
                    UpdateLeaderLine(e.Location);
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin mouse move hook failed: " + ex);
            }
        }

        private void Control_MouseUp(object sender, MouseEventArgs e)
        {
            try
            {
                if (e.Button == MouseButtons.Left)
                {
                    ClearLeaderLine();
                    if (assignments.EndHeadingDrag(e.Location, point => ConvertScreenToCoordinate(point, GetRenderParams()), delegate { }) ||
                        assignments.EndSpeedClick(e.Location))
                    {
                        return;
                    }
                }
                else if (e.Button == MouseButtons.Right)
                {
                    if (assignments.EndSpeedClick(e.Location))
                    {
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin mouse up hook failed: " + ex);
            }
        }

        private static MethodInfo GetMethod(Type type, string name, BindingFlags flags)
        {
            MethodInfo method = type.GetMethod(name, flags);
            if (method == null)
            {
                throw new MissingMethodException(type.FullName, name);
            }

            return method;
        }

        private static MethodInfo GetMethod(Type type, string name, BindingFlags flags, Type[] parameterTypes)
        {
            MethodInfo method = type.GetMethod(name, flags, null, parameterTypes, null);
            if (method == null)
            {
                throw new MissingMethodException(type.FullName, name);
            }

            return method;
        }

        private object GetRenderParams()
        {
            return getRenderParamsMethod.Invoke(control, new object[] { false });
        }

        private Coordinate ConvertScreenToCoordinate(DrawingPoint point, object renderParams)
        {
            var vector = new SharpDxVector2(point.X, point.Y);
            return (Coordinate)convertScreenToLlMethod.Invoke(control, new[] { (object)vector, renderParams });
        }

        private SharpDxVector2 ConvertCoordinateToScreen(Coordinate coordinate, object renderParams)
        {
            return (SharpDxVector2)convertLlToScreenMethod.Invoke(control, new[] { (object)coordinate, renderParams });
        }

        private SharpDxVector2 GetTrackScreenLocation(Track track)
        {
            return (SharpDxVector2)getScreenLocationMethod.Invoke(control, new object[] { track, false });
        }

        private void BeginLeaderLine(DrawingPoint clientEnd)
        {
            if (headingLineActive || assignments.ActiveTrack == null)
            {
                return;
            }

            headingLineActive = true;
            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("Begin overlay heading leader line");
            }
            UpdateLeaderLine(clientEnd);
        }

        private void UpdateLeaderLine(DrawingPoint clientEnd)
        {
            if (!headingLineActive || assignments.ActiveTrack == null)
            {
                return;
            }

            if (leaderOverlay == null || leaderOverlay.IsDisposed)
            {
                leaderOverlay = new HeadingLeaderOverlay();
            }

            object renderParams = GetRenderParams();
            RDP.RadarTrack radar = ResolveRadarTrack(assignments.ActiveTrack);
            Coordinate aircraftLocation = radar != null && radar.LatLong != null ? radar.LatLong : assignments.ActiveTrack.GetLocation();
            Coordinate targetLocation = ConvertScreenToCoordinate(clientEnd, renderParams);
            double rawHeading = HeadingCalculator.CalculateDisplayHeading(aircraftLocation, targetLocation, control);
            int heading = SnapHeading((int)Math.Round(rawHeading, MidpointRounding.AwayFromZero));
            Point trackPoint;
            if (!TryGetLeaderStartPoint(assignments.ActiveTrack, aircraftLocation, renderParams, out trackPoint))
            {
                leaderOverlay.HideLine();
                return;
            }

            PointF currentVector;
            if (!TryGetCurrentTrackVector(radar, aircraftLocation, renderParams, out currentVector))
            {
                currentVector = GetProjectedHeadingVector(aircraftLocation, heading, renderParams, new PointF(clientEnd.X - trackPoint.X, clientEnd.Y - trackPoint.Y));
            }

            PointF leaderVector = NormalizeVector(new PointF(clientEnd.X - trackPoint.X, clientEnd.Y - trackPoint.Y));
            // The cursor direction turned by the 5° snap is the assigned heading on screen (no magnetic variation involved).
            PointF assignedVector = RotateScreenVector(leaderVector, NormalizeSignedHeadingDelta(heading - rawHeading));
            Point[] path = TryBuildPredictedTurnPath(radar, aircraftLocation, renderParams, trackPoint, clientEnd, currentVector, assignedVector)
                ?? BuildTurnPredictionPath(trackPoint, clientEnd, currentVector, leaderVector);
            leaderOverlay.UpdatePath(control, path, heading.ToString("D3"));
        }

        private bool TryGetLeaderStartPoint(Track track, Coordinate aircraftLocation, object renderParams, out Point trackPoint)
        {
            Point anchor;
            if (assignments.TryGetActiveTrackAnchor(control, out anchor) && LooksUsableTrackPoint(anchor))
            {
                trackPoint = anchor;
                return true;
            }

            if (TryConvertTrackLocation(track, aircraftLocation, renderParams, out trackPoint))
            {
                return true;
            }

            trackPoint = Point.Empty;
            return false;
        }

        private bool TryConvertTrackLocation(Track track, Coordinate aircraftLocation, object renderParams, out Point trackPoint)
        {
            trackPoint = Point.Empty;
            try
            {
                SharpDxVector2 screen = GetTrackScreenLocation(track);
                Point point = new Point((int)Math.Round(screen.X), (int)Math.Round(screen.Y));
                if (LooksUsableTrackPoint(point))
                {
                    trackPoint = point;
                    return true;
                }
            }
            catch
            {
            }

            try
            {
                SharpDxVector2 screen = ConvertCoordinateToScreen(aircraftLocation, renderParams);
                Point point = new Point((int)Math.Round(screen.X), (int)Math.Round(screen.Y));
                if (LooksUsableTrackPoint(point))
                {
                    trackPoint = point;
                    return true;
                }
            }
            catch
            {
            }

            return false;
        }

        private bool LooksUsableTrackPoint(Point point)
        {
            return point.X > 3
                && point.Y > 3
                && point.X < control.ClientSize.Width - 3
                && point.Y < control.ClientSize.Height - 3;
        }

        private bool TryGetCurrentTrackVector(RDP.RadarTrack radar, Coordinate aircraftLocation, object renderParams, out PointF vector)
        {
            vector = PointF.Empty;
            PointF currentScreen;
            if (radar != null && radar.PositionHistory != null && TryConvertCoordinateToPoint(aircraftLocation, renderParams, out currentScreen))
            {
                DateTime bestTimestamp = DateTime.MinValue;
                foreach (RDP.RadarTrackHistory sample in radar.PositionHistory)
                {
                    if (sample == null || sample.IsCoast || sample.LatLong == null || sample.Timestamp < bestTimestamp)
                    {
                        continue;
                    }

                    PointF sampleScreen;
                    if (!TryConvertCoordinateToPoint(sample.LatLong, renderParams, out sampleScreen))
                    {
                        continue;
                    }

                    PointF candidate = Subtract(currentScreen, sampleScreen);
                    if (VectorLength(candidate) >= 5.0)
                    {
                        vector = NormalizeVector(candidate);
                        bestTimestamp = sample.Timestamp;
                    }
                }

                if (VectorLength(vector) > 0.5)
                {
                    return true;
                }
            }

            if (radar != null && TryGetProjectedHeadingVector(aircraftLocation, radar.Heading, renderParams, out vector))
            {
                return true;
            }

            return false;
        }

        private PointF GetProjectedHeadingVector(Coordinate aircraftLocation, double heading, object renderParams, PointF fallback)
        {
            PointF vector;
            return TryGetProjectedHeadingVector(aircraftLocation, heading, renderParams, out vector)
                ? vector
                : NormalizeVector(fallback);
        }

        private bool TryGetProjectedHeadingVector(Coordinate aircraftLocation, double heading, object renderParams, out PointF vector)
        {
            vector = PointF.Empty;
            try
            {
                Coordinate ahead = Conversions.CalculateLLFromBearingRange(aircraftLocation, 10.0, heading);
                PointF originScreen;
                PointF aheadScreen;
                if (!TryConvertCoordinateToPoint(aircraftLocation, renderParams, out originScreen) ||
                    !TryConvertCoordinateToPoint(ahead, renderParams, out aheadScreen))
                {
                    return false;
                }

                vector = Subtract(aheadScreen, originScreen);
                if (VectorLength(vector) < 0.5)
                {
                    return false;
                }

                vector = NormalizeVector(vector);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private bool TryConvertCoordinateToPoint(Coordinate coordinate, object renderParams, out PointF point)
        {
            point = PointF.Empty;
            try
            {
                SharpDxVector2 screen = ConvertCoordinateToScreen(coordinate, renderParams);
                if (Double.IsNaN(screen.X) || Double.IsNaN(screen.Y) || Double.IsInfinity(screen.X) || Double.IsInfinity(screen.Y))
                {
                    return false;
                }

                point = new PointF(screen.X, screen.Y);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// The turn the aircraft will fly, drawn to scale: a straight lead for pilot reaction, an arc at the
        /// aircraft's turn radius (from radar ground speed), then the assigned heading out to the cursor.
        /// Null when there is no usable ground speed or screen scale.
        /// </summary>
        private Point[] TryBuildPredictedTurnPath(RDP.RadarTrack radar, Coordinate aircraftLocation, object renderParams, Point start, Point end, PointF currentVector, PointF assignedVector)
        {
            double groundSpeed = radar == null ? 0.0 : radar.GroundSpeed;
            double pixelsPerNm;
            if (groundSpeed < MinPredictionGroundSpeedKnots || !TryGetPixelsPerNm(aircraftLocation, renderParams, out pixelsPerNm))
            {
                return null;
            }

            currentVector = NormalizeVector(currentVector);
            assignedVector = NormalizeVector(assignedVector);
            double turnDegrees = ScreenAngleDegrees(currentVector, assignedVector);
            PointF position = new PointF(start.X, start.Y);
            var points = new List<Point> { start };

            if (Math.Abs(turnDegrees) >= MinTurnAngleDegrees)
            {
                position = Add(position, Scale(currentVector, groundSpeed * PilotReactionSeconds / 3600.0 * pixelsPerNm));
                points.Add(ToClientPoint(position));

                PointF center = Add(position, Scale(GetTurnNormal(currentVector, turnDegrees > 0.0), TurnRadiusNm(groundSpeed) * pixelsPerNm));
                PointF spoke = Subtract(position, center);
                for (int i = 1; i <= TurnArcSampleCount; i++)
                {
                    position = Add(center, RotateScreenVector(spoke, turnDegrees * i / TurnArcSampleCount));
                    points.Add(ToClientPoint(position));
                }
            }

            double outbound = Dot(Subtract(new PointF(end.X, end.Y), position), assignedVector);
            points.Add(ToClientPoint(Add(position, Scale(assignedVector, Math.Max(outbound, MinRolloutPixels)))));
            return points.ToArray();
        }

        /// <summary>Turn radius in NM: the wider of a rate-one turn (3°/s) and a turn at <see cref="MaxBankDegrees"/>.</summary>
        internal static double TurnRadiusNm(double groundSpeedKnots)
        {
            double rateOne = groundSpeedKnots / (60.0 * Math.PI);
            double metresPerSecond = groundSpeedKnots * 1852.0 / 3600.0;
            double bankLimited = metresPerSecond * metresPerSecond / (9.80665 * Math.Tan(MaxBankDegrees * Math.PI / 180.0)) / 1852.0;
            return Math.Max(rateOne, bankLimited);
        }

        private bool TryGetPixelsPerNm(Coordinate aircraftLocation, object renderParams, out double pixelsPerNm)
        {
            pixelsPerNm = 0.0;
            try
            {
                Coordinate tenNmEast = Conversions.CalculateLLFromBearingRange(aircraftLocation, 10.0, 90.0);
                PointF origin;
                PointF east;
                if (!TryConvertCoordinateToPoint(aircraftLocation, renderParams, out origin) ||
                    !TryConvertCoordinateToPoint(tenNmEast, renderParams, out east))
                {
                    return false;
                }

                pixelsPerNm = VectorLength(Subtract(east, origin)) / 10.0;
                return pixelsPerNm > 0.0 && !Double.IsNaN(pixelsPerNm) && !Double.IsInfinity(pixelsPerNm);
            }
            catch
            {
                return false;
            }
        }

        private static Point ToClientPoint(PointF point)
        {
            return new Point((int)Math.Round(point.X), (int)Math.Round(point.Y));
        }

        private static Point[] BuildTurnPredictionPath(DrawingPoint start, DrawingPoint end, PointF currentVector, PointF assignedVector)
        {
            double dx = end.X - start.X;
            double dy = end.Y - start.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            currentVector = NormalizeVector(currentVector);
            assignedVector = NormalizeVector(assignedVector);
            double signedTurnAngle = ScreenAngleDegrees(currentVector, assignedVector);
            double turnAngle = Math.Abs(signedTurnAngle);
            if (length < MinCurvedLeaderPixels || turnAngle < MinTurnAngleDegrees || turnAngle >= 170.0)
            {
                return new[] { start, end };
            }

            double lengthBlend = Clamp((length - MinCurvedLeaderPixels) / (FullCurvedLeaderPixels - MinCurvedLeaderPixels), 0.0, 1.0);
            double leadLength = Clamp(length * (0.06 + 0.03 * lengthBlend), MinTurnLeadPixels, Math.Min(MaxTurnLeadPixels, length * 0.20));
            Point[] points;
            if (TryBuildBoundedTurnPath(start, end, currentVector, assignedVector, signedTurnAngle, length, lengthBlend, leadLength, out points))
            {
                return points;
            }

            return new[] { start, end };
        }

        private static bool TryBuildBoundedTurnPath(
            Point start,
            Point end,
            PointF currentVector,
            PointF assignedVector,
            double signedTurnAngle,
            double leaderLength,
            double lengthBlend,
            double leadLength,
            out Point[] points)
        {
            points = null;
            PointF endPoint = new PointF(end.X, end.Y);
            PointF leadEnd = Add(start, Scale(currentVector, leadLength));
            if (VectorLength(Subtract(endPoint, leadEnd)) < 12.0)
            {
                return false;
            }

            bool rightTurn = signedTurnAngle > 0.0;
            PointF turnNormal = GetTurnNormal(currentVector, rightTurn);
            double turnAngle = Math.Abs(signedTurnAngle);
            double angleBlend = Clamp(turnAngle / 140.0, 0.0, 1.0);
            double radius = Clamp(
                leaderLength * (0.10 + 0.09 * lengthBlend + 0.03 * angleBlend),
                10.0,
                Math.Min(110.0, leaderLength * 0.28));

            PointF center = PointF.Empty;
            double distanceToCenter = 0.0;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                center = Add(leadEnd, Scale(turnNormal, radius));
                distanceToCenter = VectorLength(Subtract(endPoint, center));
                if (distanceToCenter > radius + 8.0)
                {
                    break;
                }

                radius *= 0.65;
            }

            if (radius < 6.0 || distanceToCenter <= radius + 4.0 || Double.IsNaN(radius) || Double.IsInfinity(radius))
            {
                return false;
            }

            PointF arcEnd;
            double sweepDegrees;
            if (!TryFindTangentArcEnd(leadEnd, endPoint, center, radius, rightTurn, out arcEnd, out sweepDegrees))
            {
                return false;
            }

            if (VectorLength(Subtract(endPoint, arcEnd)) < 8.0)
            {
                return false;
            }

            points = BuildArcPath(start, leadEnd, leadEnd, arcEnd, end, center, sweepDegrees);
            return true;
        }

        private static bool TryFindTangentArcEnd(
            PointF arcStart,
            PointF end,
            PointF center,
            double radius,
            bool rightTurn,
            out PointF arcEnd,
            out double sweepDegrees)
        {
            arcEnd = PointF.Empty;
            sweepDegrees = 0.0;

            PointF toEnd = Subtract(end, center);
            double distanceToEnd = VectorLength(toEnd);
            if (distanceToEnd <= radius + 0.001)
            {
                return false;
            }

            double startAngle = Math.Atan2(arcStart.Y - center.Y, arcStart.X - center.X);
            double endBearing = Math.Atan2(toEnd.Y, toEnd.X);
            double tangentOffset = Math.Acos(Clamp(radius / distanceToEnd, -1.0, 1.0));
            double bestScore = Double.MaxValue;
            PointF bestPoint = PointF.Empty;
            double bestSweep = 0.0;

            for (int i = 0; i < 2; i++)
            {
                double candidateAngle = endBearing + (i == 0 ? tangentOffset : -tangentOffset);
                PointF candidate = new PointF(
                    (float)(center.X + Math.Cos(candidateAngle) * radius),
                    (float)(center.Y + Math.Sin(candidateAngle) * radius));
                PointF toMouse = Subtract(end, candidate);
                double straightLength = VectorLength(toMouse);
                if (straightLength < 8.0)
                {
                    continue;
                }

                PointF outgoing = Scale(toMouse, 1.0 / straightLength);
                PointF tangent = rightTurn
                    ? new PointF((float)-Math.Sin(candidateAngle), (float)Math.Cos(candidateAngle))
                    : new PointF((float)Math.Sin(candidateAngle), (float)-Math.Cos(candidateAngle));
                double tangentMatch = Dot(outgoing, tangent);
                if (tangentMatch < 0.92)
                {
                    continue;
                }

                double sweep = rightTurn
                    ? NormalizePositiveRadians(candidateAngle - startAngle)
                    : -NormalizePositiveRadians(startAngle - candidateAngle);
                double sweepSize = Math.Abs(sweep);
                if (sweepSize < MinTurnAngleDegrees * Math.PI / 180.0)
                {
                    continue;
                }

                double score = sweepSize + (1.0 - tangentMatch) * 12.0;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestPoint = candidate;
                    bestSweep = sweep;
                }
            }

            if (bestScore == Double.MaxValue)
            {
                return false;
            }

            arcEnd = bestPoint;
            sweepDegrees = bestSweep * 180.0 / Math.PI;
            return true;
        }

        private static Point[] BuildArcPath(Point start, PointF leadEnd, PointF arcStart, PointF arcEnd, Point end, PointF center, double signedTurnAngle)
        {
            var points = new List<Point>(CurveSampleCount + 5)
            {
                start,
                RoundPoint(leadEnd)
            };

            if (VectorLength(Subtract(arcStart, leadEnd)) > 1.5)
            {
                points.Add(RoundPoint(arcStart));
            }

            double startAngle = Math.Atan2(arcStart.Y - center.Y, arcStart.X - center.X);
            double sweep = signedTurnAngle * Math.PI / 180.0;
            double radius = VectorLength(Subtract(arcStart, center));

            for (int i = 1; i <= CurveSampleCount; i++)
            {
                double t = i / (double)CurveSampleCount;
                double angle = startAngle + sweep * t;
                PointF arcPoint = new PointF(
                    (float)(center.X + Math.Cos(angle) * radius),
                    (float)(center.Y + Math.Sin(angle) * radius));
                points.Add(RoundPoint(arcPoint));
            }

            if (VectorLength(Subtract(new PointF(end.X, end.Y), arcEnd)) > 1.5)
            {
                points.Add(end);
            }

            return points.ToArray();
        }

        private static Point[] BuildCubicPath(Point start, PointF leadEnd, PointF controlOne, PointF controlTwo, PointF curveEnd, Point end)
        {
            Point[] points = new Point[CurveSampleCount + 3];
            points[0] = start;
            points[1] = RoundPoint(leadEnd);
            for (int i = 1; i <= CurveSampleCount; i++)
            {
                double t = i / (double)CurveSampleCount;
                points[i + 1] = RoundPoint(CubicBezier(leadEnd, controlOne, controlTwo, curveEnd, t));
            }

            points[points.Length - 1] = end;
            return points;
        }

        private static RDP.RadarTrack ResolveRadarTrack(Track track)
        {
            if (track == null)
            {
                return null;
            }

            RDP.RadarTrack radar = track.GetRadarTrack();
            if (radar == null)
            {
                FDP2.FDR fdr = track.GetFDR(false);
                radar = fdr == null ? null : fdr.CoupledTrack;
            }

            return radar;
        }

        private static DrawingPoint SnapEndPoint(DrawingPoint start, DrawingPoint mouse, int heading)
        {
            double dx = mouse.X - start.X;
            double dy = mouse.Y - start.Y;
            double length = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));
            double radians = heading * Math.PI / 180.0;
            int x = start.X + (int)Math.Round(Math.Sin(radians) * length);
            int y = start.Y - (int)Math.Round(Math.Cos(radians) * length);
            return new DrawingPoint(x, y);
        }

        private static int SnapHeading(int heading)
        {
            int snapped = (int)(Math.Round(heading / 5.0, MidpointRounding.AwayFromZero) * 5);
            return NormalizeHeading(snapped);
        }

        private static PointF HeadingToScreenVector(double heading)
        {
            double radians = heading * Math.PI / 180.0;
            return new PointF((float)Math.Sin(radians), (float)-Math.Cos(radians));
        }

        private static PointF RotateScreenVector(PointF vector, double degrees)
        {
            double radians = degrees * Math.PI / 180.0;
            double sin = Math.Sin(radians);
            double cos = Math.Cos(radians);
            return new PointF(
                (float)(vector.X * cos - vector.Y * sin),
                (float)(vector.X * sin + vector.Y * cos));
        }

        private static double ScreenAngleDegrees(PointF from, PointF to)
        {
            double radians = Math.Atan2(Cross(from, to), from.X * to.X + from.Y * to.Y);
            return radians * 180.0 / Math.PI;
        }

        private static PointF NormalizeVector(PointF vector)
        {
            double length = VectorLength(vector);
            return length < 0.001
                ? new PointF(0f, -1f)
                : new PointF((float)(vector.X / length), (float)(vector.Y / length));
        }

        private static double VectorLength(PointF vector)
        {
            return Math.Sqrt(vector.X * vector.X + vector.Y * vector.Y);
        }

        private static double NormalizeSignedHeadingDelta(double degrees)
        {
            degrees %= 360.0;
            if (degrees > 180.0)
            {
                degrees -= 360.0;
            }
            else if (degrees < -180.0)
            {
                degrees += 360.0;
            }

            return degrees;
        }

        private static double NormalizePositiveRadians(double radians)
        {
            double fullCircle = Math.PI * 2.0;
            radians %= fullCircle;
            return radians < 0.0 ? radians + fullCircle : radians;
        }

        private static PointF GetTurnNormal(PointF vector, bool right)
        {
            return right
                ? new PointF(-vector.Y, vector.X)
                : new PointF(vector.Y, -vector.X);
        }

        private static bool TryIntersectLines(
            PointF point,
            PointF direction,
            PointF otherPoint,
            PointF otherDirection,
            out PointF intersection,
            out double distance,
            out double otherDistance)
        {
            intersection = PointF.Empty;
            distance = 0.0;
            otherDistance = 0.0;

            double denominator = Cross(direction, otherDirection);
            if (Math.Abs(denominator) < 0.0001)
            {
                return false;
            }

            PointF delta = Subtract(otherPoint, point);
            distance = Cross(delta, otherDirection) / denominator;
            otherDistance = Cross(delta, direction) / denominator;
            if (distance <= 0.0 || otherDistance <= 0.0)
            {
                return false;
            }

            intersection = Add(point, Scale(direction, distance));
            return true;
        }

        private static PointF Add(PointF left, PointF right)
        {
            return new PointF(left.X + right.X, left.Y + right.Y);
        }

        private static PointF Subtract(PointF left, PointF right)
        {
            return new PointF(left.X - right.X, left.Y - right.Y);
        }

        private static PointF Scale(PointF point, double scale)
        {
            return new PointF((float)(point.X * scale), (float)(point.Y * scale));
        }

        private static PointF CubicBezier(PointF start, PointF controlOne, PointF controlTwo, PointF end, double t)
        {
            double u = 1.0 - t;
            double tt = t * t;
            double uu = u * u;
            double uuu = uu * u;
            double ttt = tt * t;

            return new PointF(
                (float)(uuu * start.X + 3.0 * uu * t * controlOne.X + 3.0 * u * tt * controlTwo.X + ttt * end.X),
                (float)(uuu * start.Y + 3.0 * uu * t * controlOne.Y + 3.0 * u * tt * controlTwo.Y + ttt * end.Y));
        }

        private static double Cross(PointF left, PointF right)
        {
            return left.X * right.Y - left.Y * right.X;
        }

        private static double Dot(PointF left, PointF right)
        {
            return left.X * right.X + left.Y * right.Y;
        }

        private static Point RoundPoint(PointF point)
        {
            return new Point((int)Math.Round(point.X), (int)Math.Round(point.Y));
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        private static int NormalizeHeading(int heading)
        {
            int normalized = heading % 360;
            return normalized < 0 ? normalized + 360 : normalized;
        }

        private void ClearLeaderLine()
        {
            if (!headingLineActive)
            {
                return;
            }

            headingLineActive = false;
            leaderOverlay?.HideLine();
            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("Clear overlay heading leader line");
            }
        }

        private void ForwardLeftClick(DrawingPoint point)
        {
            IntPtr lParam = MakeLParam(point);
            Message down = Message.Create(assignedHandle, WmLButtonDown, new IntPtr(MkLButton), lParam);
            base.WndProc(ref down);

            Message up = Message.Create(assignedHandle, WmLButtonUp, IntPtr.Zero, lParam);
            base.WndProc(ref up);
        }

        private static DrawingPoint GetClientPoint(IntPtr lParam)
        {
            int value = lParam.ToInt32();
            return new DrawingPoint(GetSignedLowWord(value), GetSignedHighWord(value));
        }

        private static IntPtr MakeLParam(DrawingPoint point)
        {
            int value = (point.Y << 16) | (point.X & 0xffff);
            return new IntPtr(value);
        }

        private static int GetSignedLowWord(int value)
        {
            return (short)(value & 0xffff);
        }

        private static int GetSignedHighWord(int value)
        {
            return (short)((value >> 16) & 0xffff);
        }

        private void Control_HandleDestroyed(object sender, EventArgs e)
        {
            removeHook(assignedHandle);
        }

        private void Control_Disposed(object sender, EventArgs e)
        {
            removeHook(assignedHandle);
        }
    }
}
