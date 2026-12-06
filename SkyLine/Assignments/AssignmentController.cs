using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using vatsys;
using vatsys.Plugin;
using SharpDxRectangleF = SharpDX.RectangleF;
using SharpDxVector2 = SharpDX.Vector2;

namespace VatSys.SkyLineAssignmentsPlugin
{
    internal sealed class AssignmentController
    {
        private const int MkLButton = 0x0001;
        private const int DragThresholdPixels = 3;
        private const int HeadingSnapDegrees = 5;
        private const int ScratchpadRestoreDelayMs = 700;
        private const int ScratchpadRestoreMaxAttempts = 6;
        private static readonly string[] ScratchpadSendMethodNames = new[]
        {
            "SendScratchpad",
            "SendScratchPad",
            "SendGlobalOps",
            "SendGlobalOpData"
        };
        private readonly Dictionary<string, string> routeCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AssignmentValue> assignments = new Dictionary<string, AssignmentValue>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> lastTextScratchpads = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly object scratchpadSyncLock = new object();
        private readonly Dictionary<string, System.Threading.Timer> scratchpadRestoreTimers = new Dictionary<string, System.Threading.Timer>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> scratchpadRestoreAttempts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private Control activeControl;
        private Track activeTrack;
        private FDP2.FDR activeFdr;
        private SharpDxRectangleF activeItemArea;
        private CustomLabelItem activeItem;
        private Point activeDownPoint;
        private bool headingCandidate;
        private bool headingDragging;
        private bool speedCandidate;

        public bool OnFdrUpdate(FDP2.FDR fdr)
        {
            if (fdr == null)
            {
                return false;
            }

            string callsign = GetCallsignKey(fdr);
            if (callsign == null)
            {
                return false;
            }

            string route = fdr.Route ?? string.Empty;
            bool assignmentChanged = TryApplyEuroScopeScratchpad(fdr);
            string previousRoute;
            if (!routeCache.TryGetValue(callsign, out previousRoute))
            {
                routeCache[callsign] = route;
                return assignmentChanged;
            }

            if (String.Equals(previousRoute, route, StringComparison.Ordinal))
            {
                return assignmentChanged;
            }

            routeCache[callsign] = route;
            AssignmentValue value;
            if (!fdr.HavePermission || !assignments.TryGetValue(callsign, out value) || !value.Heading.HasValue)
            {
                return assignmentChanged;
            }

            value.Heading = null;
            assignments[callsign] = value;
            PublishEuroScopeScratchpad(fdr, "H00", null);
            return true;
        }

        public bool ObserveScratchpad(FDP2.FDR fdr)
        {
            return TryApplyEuroScopeScratchpad(fdr);
        }

        public bool TryBeginHeadingDrag(Control control, Point point)
        {
            AssignmentHit hit = FindCustomLabelHit(control, point, AssignmentItemTypes.Heading);
            FDP2.FDR fdr = GetEditableFdr(hit.Track, control);
            if (fdr == null)
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("TryBeginHeadingDrag miss point=" + point + " track=" + (hit.Track == null ? "<null>" : hit.Track.ToString()) + " item=" + (hit.Item == null ? "<null>" : hit.Item.Type));
                }

                return false;
            }

            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("TryBeginHeadingDrag start " + fdr.Callsign + " havePermission=" + fdr.HavePermission + " point=" + point);
            }

            activeControl = control;
            activeTrack = hit.Track;
            activeFdr = fdr;
            activeItemArea = hit.Area;
            activeItem = hit.Item;
            activeDownPoint = point;
            headingCandidate = true;
            headingDragging = false;
            control.Capture = true;
            return true;
        }

        public bool HandleHeadingDrag(IntPtr wParam, Point point)
        {
            if (!headingCandidate)
            {
                return false;
            }

            if ((((int)wParam & MkLButton) == 0) || activeControl == null)
            {
                ResetHeadingDrag();
                return false;
            }

            if (!headingDragging && ExceedsDragThreshold(point, activeDownPoint))
            {
                headingDragging = true;
                activeControl.Cursor = Cursors.Cross;
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("Heading drag threshold exceeded " + (activeFdr?.Callsign ?? "<null>") + " point=" + point);
                }
            }

            return true;
        }

        public bool EndHeadingDrag(Point point, Func<Point, Coordinate> screenToCoordinate, Action<Point> forwardClick)
        {
            if (!headingCandidate)
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("EndHeadingDrag ignored: no candidate");
                }

                return false;
            }

            bool commitHeading = headingDragging;
            Control control = activeControl;
            FDP2.FDR fdr = activeFdr;
            Track track = activeTrack;
            CustomLabelItem item = activeItem;
            Point downPoint = activeDownPoint;
            ResetHeadingDrag();

            if (!commitHeading)
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("EndHeadingDrag no commit, forwarding click");
                }

                forwardClick(downPoint);
                return true;
            }

            if (fdr == null || track == null)
            {
                return true;
            }

            if (!CanEditAssignments(fdr))
            {
                return true;
            }

            Coordinate aircraftLocation = track.GetLocation();
            Coordinate targetLocation = screenToCoordinate(point);
            int heading = (int)Math.Round(HeadingCalculator.CalculateDisplayHeading(aircraftLocation, targetLocation, control), MidpointRounding.AwayFromZero);
            SetHeading(track, fdr, SnapHeading(heading), control, item);
            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("EndHeadingDrag committed " + fdr.Callsign + " heading=" + SnapHeading(heading));
            }

            return true;
        }

        public bool TryBeginSpeedClick(Control control, Point point)
        {
            AssignmentHit hit = FindCustomLabelHit(control, point, AssignmentItemTypes.Speed);
            FDP2.FDR fdr = GetEditableFdr(hit.Track, control);
            if (fdr == null)
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("TryBeginSpeedClick miss point=" + point + " track=" + (hit.Track == null ? "<null>" : hit.Track.ToString()) + " item=" + (hit.Item == null ? "<null>" : hit.Item.Type));
                }

                return false;
            }

            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("TryBeginSpeedClick start " + fdr.Callsign + " havePermission=" + fdr.HavePermission + " point=" + point);
            }

            activeControl = control;
            activeTrack = hit.Track;
            activeFdr = fdr;
            activeItemArea = hit.Area;
            activeItem = hit.Item;
            activeDownPoint = point;
            speedCandidate = true;
            control.Capture = true;
            return true;
        }

        public bool TryClearHeading(Control control, Point point)
        {
            AssignmentHit hit = FindCustomLabelHit(control, point, AssignmentItemTypes.Heading);
            FDP2.FDR fdr = GetEditableFdr(hit.Track, control);
            if (fdr == null)
            {
                return false;
            }

            string key = GetCallsignKey(fdr);
            if (key == null)
            {
                return false;
            }

            AssignmentValue value = GetAssignmentValue(key);
            if (value.Heading.HasValue)
            {
                value.Heading = null;
                assignments[key] = value;
                ApplyHeadingItem(hit.Track, fdr, hit.Item);
                RefreshVisibleItems(control, fdr);
                RequestRedraw(control);
                PublishEuroScopeScratchpad(fdr, "H00", control);
            }

            return true;
        }

        public bool EndSpeedClick(Point point)
        {
            if (!speedCandidate)
            {
                return false;
            }

            Control control = activeControl;
            FDP2.FDR fdr = activeFdr;
            Track track = activeTrack;
            CustomLabelItem item = activeItem;
            SharpDxRectangleF itemArea = activeItemArea;
            Point downPoint = activeDownPoint;
            ResetSpeedClick();

            if (control == null || fdr == null || ExceedsDragThreshold(point, downPoint))
            {
                return true;
            }

            if (!CanEditAssignments(fdr))
            {
                return true;
            }

            string token;
            Point popupLocation = GetPopupLocation(control, itemArea);
            bool useMach = ShouldUseMach(track, fdr);
            if (SpeedAssignmentForm.Prompt(control, popupLocation, fdr.Callsign, GetSpeedToken(fdr), useMach, out token))
            {
                SetSpeed(track, fdr, token, control, item);
            }

            return true;
        }

        public void AssignSpeed(FDP2.FDR fdr, Control owner, Point popupLocation, bool useMach)
        {
            if (fdr == null)
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("AssignSpeed skipped: null fdr");
                }

                return;
            }

            if (!CanEditAssignments(fdr))
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("AssignSpeed skipped: no permission " + fdr.Callsign);
                }

                return;
            }

            string token;
            if (SpeedAssignmentForm.Prompt(owner, popupLocation, fdr.Callsign, GetSpeedToken(fdr), useMach, out token))
            {
                SetSpeed(null, fdr, token, owner, null);
            }
        }

        public bool AssignSpeedFromLabel(FDP2.FDR fdr, Track track, CustomLabelItem item, Point popupLocation)
        {
            if (fdr == null)
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("AssignSpeedFromLabel skipped: null fdr");
                }

                return false;
            }

            if (!CanEditAssignments(fdr))
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("AssignSpeedFromLabel skipped: no permission " + fdr.Callsign);
                }

                return false;
            }

            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("AssignSpeedFromLabel prompt " + fdr.Callsign + " havePermission=" + fdr.HavePermission);
            }

            string token;
            if (SpeedAssignmentForm.Prompt(null, popupLocation, fdr.Callsign, GetSpeedToken(fdr), ShouldUseMach(track, fdr), out token))
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("AssignSpeedFromLabel selected " + token + " for " + fdr.Callsign);
                }

                SetSpeed(track, fdr, token, null, item);
                ApplySpeedItem(track, fdr, item);
                return true;
            }

            return false;
        }

        public bool ClearHeading(FDP2.FDR fdr)
        {
            if (fdr == null)
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("ClearHeading skipped: null fdr");
                }

                return false;
            }

            if (!CanEditAssignments(fdr))
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("ClearHeading skipped: no permission " + fdr.Callsign);
                }

                return false;
            }

            string key = GetCallsignKey(fdr);
            if (key == null)
            {
                return false;
            }

            AssignmentValue value = GetAssignmentValue(key);
            if (value.Heading.HasValue)
            {
                value.Heading = null;
                assignments[key] = value;
                PublishEuroScopeScratchpad(fdr, "H00", null);
                return true;
            }

            return false;
        }

        public bool ClearSpeed(FDP2.FDR fdr, Track track, CustomLabelItem item)
        {
            if (fdr == null)
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("ClearSpeed skipped: null fdr");
                }

                return false;
            }

            if (!CanEditAssignments(fdr))
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("ClearSpeed skipped: no permission " + fdr.Callsign);
                }

                return false;
            }

            string key = GetCallsignKey(fdr);
            if (key == null)
            {
                return false;
            }

            AssignmentValue value = GetAssignmentValue(key);
            if (String.IsNullOrEmpty(value.Speed))
            {
                return false;
            }

            SetSpeed(track, fdr, null, null, item);
            return true;
        }

        public void ApplyHeadingItem(FDP2.FDR fdr, CustomLabelItem item)
        {
            ApplyHeadingItem(null, fdr, item);
        }

        public void ApplyHeadingItem(Track track, FDP2.FDR fdr, CustomLabelItem item)
        {
            if (item == null)
            {
                return;
            }

            ApplyBaseItem(item, AssignmentItemTypes.Heading, GetHeadingText(fdr), track, fdr);
        }

        public void ApplySpeedItem(FDP2.FDR fdr, CustomLabelItem item)
        {
            ApplySpeedItem(null, fdr, item);
        }

        public void ApplySpeedItem(Track track, FDP2.FDR fdr, CustomLabelItem item)
        {
            if (item == null)
            {
                return;
            }

            ApplyBaseItem(item, AssignmentItemTypes.Speed, GetSpeedText(fdr), track, fdr);
            if (HasSpeed(fdr))
            {
                item.ForeColourIdentity = Colours.Identities.Custom;
                item.CustomForeColour = new CustomColour(255, 70, 70);
            }
        }

        public void ApplyLabelColour(Track track, FDP2.FDR fdr, CustomLabelItem item)
        {
            if (item == null)
            {
                return;
            }

            item.ForeColourIdentity = Colours.Identities.Default;
            item.CustomForeColour = null;
        }

        public string GetHeadingText(FDP2.FDR fdr)
        {
            AssignmentValue value;
            return TryGetAssignment(fdr, out value) && value.Heading.HasValue
                ? "H" + value.Heading.Value.ToString("D3")
                : "AHDG";
        }

        public string GetSpeedText(FDP2.FDR fdr)
        {
            AssignmentValue value;
            return TryGetAssignment(fdr, out value) && !String.IsNullOrEmpty(value.Speed)
                ? value.Speed
                : "ASP";
        }

        public bool HasSpeed(FDP2.FDR fdr)
        {
            AssignmentValue value;
            return TryGetAssignment(fdr, out value) && !String.IsNullOrEmpty(value.Speed);
        }

        public Track ActiveTrack => headingCandidate ? activeTrack : null;

        public bool IsHeadingDragging => headingDragging;

        public bool TryGetActiveTrackAnchor(Control control, out Point anchor)
        {
            anchor = Point.Empty;
            if (control == null || activeTrack == null)
            {
                return false;
            }

            try
            {
                FieldInfo clickSpotsField = control.GetType().GetField("clickSpots", BindingFlags.Instance | BindingFlags.NonPublic);
                IEnumerable clickSpots = clickSpotsField == null ? null : clickSpotsField.GetValue(control) as IEnumerable;
                if (clickSpots == null)
                {
                    return false;
                }

                Point labelCenter = CenterOf(activeItemArea);
                Point best = Point.Empty;
                string bestItemType = String.Empty;
                string bestCategory = String.Empty;
                double bestScore = double.MaxValue;

                foreach (object clickSpot in clickSpots)
                {
                    AssignmentHit hit = GetTrackClickSpotHit(clickSpot);
                    if (hit.Track == null || (!ReferenceEquals(hit.Track, activeTrack) && !Equals(hit.Track, activeTrack)))
                    {
                        continue;
                    }

                    Point center = CenterOf(hit.Area);
                    if (!control.ClientRectangle.Contains(center))
                    {
                        continue;
                    }

                    bool customItem = hit.Item != null;
                    bool isActiveItem = hit.Item != null && activeItem != null && ReferenceEquals(hit.Item, activeItem);
                    if (isActiveItem)
                    {
                        continue;
                    }

                    bool likelyAircraftSymbol = !customItem && IsAircraftSymbolCategory(hit.Category);
                    double dx = center.X - labelCenter.X;
                    double dy = center.Y - labelCenter.Y;
                    double distance = Math.Sqrt(dx * dx + dy * dy);
                    double area = Math.Max(1.0, hit.Area.Width * hit.Area.Height);
                    double score = (likelyAircraftSymbol ? 0.0 : customItem ? 20000.0 : 10000.0)
                        + distance
                        + area / 50.0;

                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = center;
                        bestItemType = hit.Item == null ? String.Empty : hit.Item.Type;
                        bestCategory = hit.Category;
                    }
                }

                if (bestScore < double.MaxValue)
                {
                    anchor = best;
                    if (PluginLog.DebugEnabled)
                    {
                        PluginLog.Write("Active track anchor clickspot=" + anchor + " labelCenter=" + labelCenter + " item=" + bestItemType + " category=" + bestCategory + " score=" + bestScore.ToString("0.0"));
                    }

                    return true;
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin anchor lookup failed: " + ex);
            }

            return false;
        }

        private AssignmentHit FindCustomLabelHit(Control control, Point point, string itemType)
        {
            if (control == null)
            {
                return AssignmentHit.Empty;
            }

            try
            {
                FieldInfo clickSpotsField = control.GetType().GetField("clickSpots", BindingFlags.Instance | BindingFlags.NonPublic);
                if (clickSpotsField == null)
                {
                    return AssignmentHit.Empty;
                }

                IEnumerable clickSpots = clickSpotsField.GetValue(control) as IEnumerable;
                if (clickSpots == null)
                {
                    return AssignmentHit.Empty;
                }

                var vector = new SharpDxVector2(point.X, point.Y);
                foreach (object clickSpot in clickSpots)
                {
                    AssignmentHit hit = GetCustomLabelHit(clickSpot, vector, itemType);
                    if (hit.Track != null)
                    {
                        return hit;
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin clickspot lookup failed: " + ex);
            }

            return AssignmentHit.Empty;
        }

        private static AssignmentHit GetCustomLabelHit(object clickSpot, SharpDxVector2 point, string itemType)
        {
            if (clickSpot == null)
            {
                return AssignmentHit.Empty;
            }

            Type type = clickSpot.GetType();
            FieldInfo areaField = type.GetField("Area", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo valueField = type.GetField("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo customLabelItemField = type.GetField("CustomLabelItem", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (areaField == null || valueField == null || customLabelItemField == null)
            {
                return AssignmentHit.Empty;
            }

            var area = (SharpDxRectangleF)areaField.GetValue(clickSpot);
            if (!area.Contains(point))
            {
                return AssignmentHit.Empty;
            }

            CustomLabelItem item = customLabelItemField.GetValue(clickSpot) as CustomLabelItem;
            if (item == null || !String.Equals(item.Type, itemType, StringComparison.Ordinal))
            {
                return AssignmentHit.Empty;
            }

            return new AssignmentHit(valueField.GetValue(clickSpot) as Track, area, item);
        }

        private IEnumerable<AssignmentHit> FindCustomLabelHits(Control control)
        {
            if (control == null)
            {
                yield break;
            }

            FieldInfo clickSpotsField = control.GetType().GetField("clickSpots", BindingFlags.Instance | BindingFlags.NonPublic);
            if (clickSpotsField == null)
            {
                yield break;
            }

            IEnumerable clickSpots = clickSpotsField.GetValue(control) as IEnumerable;
            if (clickSpots == null)
            {
                yield break;
            }

            foreach (object clickSpot in clickSpots)
            {
                AssignmentHit hit = GetCustomLabelHit(clickSpot);
                if (hit.Track != null && hit.Item != null)
                {
                    yield return hit;
                }
            }
        }

        private static AssignmentHit GetCustomLabelHit(object clickSpot)
        {
            if (clickSpot == null)
            {
                return AssignmentHit.Empty;
            }

            Type type = clickSpot.GetType();
            FieldInfo areaField = type.GetField("Area", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo valueField = type.GetField("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo customLabelItemField = type.GetField("CustomLabelItem", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (areaField == null || valueField == null || customLabelItemField == null)
            {
                return AssignmentHit.Empty;
            }

            CustomLabelItem item = customLabelItemField.GetValue(clickSpot) as CustomLabelItem;
            if (item == null)
            {
                return AssignmentHit.Empty;
            }

            var area = (SharpDxRectangleF)areaField.GetValue(clickSpot);
            return new AssignmentHit(valueField.GetValue(clickSpot) as Track, area, item);
        }

        private static AssignmentHit GetTrackClickSpotHit(object clickSpot)
        {
            if (clickSpot == null)
            {
                return AssignmentHit.Empty;
            }

            Type type = clickSpot.GetType();
            FieldInfo areaField = type.GetField("Area", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo valueField = type.GetField("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo customLabelItemField = type.GetField("CustomLabelItem", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo categoryField = type.GetField("Category", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (areaField == null || valueField == null)
            {
                return AssignmentHit.Empty;
            }

            Track track = valueField.GetValue(clickSpot) as Track;
            if (track == null)
            {
                return AssignmentHit.Empty;
            }

            var area = (SharpDxRectangleF)areaField.GetValue(clickSpot);
            CustomLabelItem item = customLabelItemField == null ? null : customLabelItemField.GetValue(clickSpot) as CustomLabelItem;
            object category = categoryField == null ? null : categoryField.GetValue(clickSpot);
            return new AssignmentHit(track, area, item, category == null ? String.Empty : category.ToString());
        }

        private static Point CenterOf(SharpDxRectangleF area)
        {
            return new Point(
                (int)Math.Round(area.Left + area.Width / 2.0f),
                (int)Math.Round(area.Top + area.Height / 2.0f));
        }

        private static bool IsAircraftSymbolCategory(string category)
        {
            if (String.IsNullOrEmpty(category))
            {
                return false;
            }

            return category.IndexOf("track", StringComparison.OrdinalIgnoreCase) >= 0
                || category.IndexOf("aircraft", StringComparison.OrdinalIgnoreCase) >= 0
                || category.IndexOf("symbol", StringComparison.OrdinalIgnoreCase) >= 0
                || category.IndexOf("position", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static FDP2.FDR GetTrackFdr(Track track, Control control)
        {
            if (track == null)
            {
                return null;
            }

            PropertyInfo asdTypeProperty = control == null ? null : control.GetType().GetProperty("ASDType");
            bool asmgcs = asdTypeProperty != null && Convert.ToInt32(asdTypeProperty.GetValue(control, null)) == 2;

            FDP2.FDR fdr = track.GetFDR(asmgcs);
            return fdr;
        }

        private static FDP2.FDR GetEditableFdr(Track track, Control control)
        {
            FDP2.FDR fdr = GetTrackFdr(track, control);
            return CanEditAssignments(fdr) ? fdr : null;
        }

        private static bool CanEditAssignments(FDP2.FDR fdr)
        {
            return fdr != null && fdr.HavePermission;
        }

        private void SetHeading(Track track, FDP2.FDR fdr, int heading, Control redrawControl, CustomLabelItem item)
        {
            string key = GetCallsignKey(fdr);
            if (key == null || !CanEditAssignments(fdr))
            {
                return;
            }

            AssignmentValue value = GetAssignmentValue(key);
            value.Heading = NormalizeHeading(heading);
            assignments[key] = value;
            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("SetHeading " + key + " H" + value.Heading.Value.ToString("D3"));
            }

            PrimeRouteCache(fdr);
            ApplyHeadingItem(track, fdr, item);
            RefreshVisibleItems(redrawControl, fdr);
            RequestRedraw(redrawControl);
            PublishEuroScopeScratchpad(fdr, "H" + value.Heading.Value.ToString(), redrawControl);
        }

        private void SetSpeed(Track track, FDP2.FDR fdr, string speed, Control redrawControl, CustomLabelItem item)
        {
            string key = GetCallsignKey(fdr);
            if (key == null || !CanEditAssignments(fdr))
            {
                return;
            }

            string token = String.IsNullOrWhiteSpace(speed) ? null : speed.Trim().ToUpperInvariant();
            AssignmentValue value = GetAssignmentValue(key);
            value.Speed = IsSpeedClearToken(token) ? null : token;
            assignments[key] = value;
            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("SetSpeed " + key + " " + (value.Speed ?? "<clear>"));
            }

            PrimeRouteCache(fdr);
            ApplySpeedItem(track, fdr, item);
            RefreshVisibleItems(redrawControl, fdr);
            RequestRedraw(redrawControl);
            if (!String.IsNullOrEmpty(value.Speed))
            {
                PublishEuroScopeScratchpad(fdr, NormalizeEuroScopeSpeedToken(value.Speed), redrawControl);
            }
            else
            {
                PublishEuroScopeScratchpad(fdr, "S00", redrawControl);
            }
        }

        private bool TryApplyEuroScopeScratchpad(FDP2.FDR fdr)
        {
            string key = GetCallsignKey(fdr);
            if (key == null)
            {
                return false;
            }

            string scratchpad = fdr.LabelOpData ?? string.Empty;
            string token = scratchpad.Trim().ToUpperInvariant();
            AssignmentValue value = GetAssignmentValue(key);
            bool assignmentToken = TryApplyEuroScopeScratchpadToken(token, ref value);
            if (!assignmentToken)
            {
                lastTextScratchpads[key] = scratchpad;
                return false;
            }

            AssignmentValue previous = GetAssignmentValue(key);
            bool changed = previous.Heading != value.Heading || !String.Equals(previous.Speed, value.Speed, StringComparison.Ordinal);

            if (changed)
            {
                assignments[key] = value;
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("Applied EuroScope scratchpad " + key + " " + token);
                }
            }

            return changed;
        }

        private static bool TryApplyEuroScopeScratchpadToken(string token, ref AssignmentValue value)
        {
            if (token.Length < 2)
            {
                return false;
            }

            if (String.Equals(token, "H00", StringComparison.Ordinal))
            {
                value.Heading = null;
                return true;
            }

            if (IsSpeedClearToken(token))
            {
                value.Speed = null;
                return true;
            }

            int heading;
            if (token[0] == 'H' && token.Length <= 4 && IsAllDigits(token.Substring(1)) && Int32.TryParse(token.Substring(1), out heading))
            {
                value.Heading = NormalizeHeading(heading);
                return true;
            }

            if (token[0] == 'S' && IsAllDigits(token.Substring(1)))
            {
                value.Speed = "S" + token.Substring(1).PadLeft(3, '0');
                return true;
            }

            string machSpeed;
            if (TryNormalizeMachSpeedToken(token, out machSpeed))
            {
                value.Speed = machSpeed;
                return true;
            }

            return false;
        }

        private void PublishEuroScopeScratchpad(FDP2.FDR fdr, string token, Control marshalControl)
        {
            if (fdr == null || String.IsNullOrWhiteSpace(token))
            {
                return;
            }

            string key = GetCallsignKey(fdr);
            if (key == null)
            {
                return;
            }

            token = NormalizeOutboundScratchpadToken(token);
            string current = fdr.LabelOpData ?? string.Empty;
            string original;
            if (!lastTextScratchpads.TryGetValue(key, out original))
            {
                AssignmentValue ignored = default(AssignmentValue);
                original = TryApplyEuroScopeScratchpadToken(current.Trim().ToUpperInvariant(), ref ignored) ? string.Empty : current;
            }

            try
            {
                fdr.LabelOpData = token;
                string publishError;
                bool published = TrySendScratchpad(fdr, out publishError);
                if (!published)
                {
                    PluginLog.Write("EuroScope scratchpad publish send failed " + key + " " + token + " error=" + publishError);
                }

                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("Published EuroScope scratchpad " + key + " " + token + " restore=" + original + " sent=" + published);
                }

                ScheduleScratchpadRestore(fdr, key, token, original, marshalControl);
            }
            catch (Exception ex)
            {
                PluginLog.Write("EuroScope scratchpad publish exception " + key + " " + token + " ex=" + ex);
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin EuroScope scratchpad publish failed: " + ex);
            }
        }

        private void ScheduleScratchpadRestore(FDP2.FDR fdr, string key, string token, string original, Control marshalControl)
        {
            lock (scratchpadSyncLock)
            {
                System.Threading.Timer existingTimer;
                if (scratchpadRestoreTimers.TryGetValue(key, out existingTimer))
                {
                    existingTimer.Dispose();
                }

                scratchpadRestoreAttempts[key] = 0;
                // Callbacks carry their own timer so ones queued by a superseded timer can be recognised and dropped.
                System.Threading.Timer timer = null;
                timer = new System.Threading.Timer(_ => QueueRestoreScratchpad(fdr, key, token, original, timer, marshalControl), null, ScratchpadRestoreDelayMs, ScratchpadRestoreDelayMs);
                scratchpadRestoreTimers[key] = timer;
            }
        }

        private void QueueRestoreScratchpad(FDP2.FDR fdr, string key, string token, string original, System.Threading.Timer owner, Control marshalControl)
        {
            try
            {
                if (marshalControl != null && !marshalControl.IsDisposed && marshalControl.IsHandleCreated)
                {
                    marshalControl.BeginInvoke((MethodInvoker)(() => RestoreScratchpad(fdr, key, token, original, owner)));
                    return;
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin EuroScope scratchpad marshal failed: " + ex);
            }

            RestoreScratchpad(fdr, key, token, original, owner);
        }

        private void RestoreScratchpad(FDP2.FDR fdr, string key, string token, string original, System.Threading.Timer owner)
        {
            try
            {
                bool finished = false;
                lock (scratchpadSyncLock)
                {
                    System.Threading.Timer timer;
                    if (owner == null || !scratchpadRestoreTimers.TryGetValue(key, out timer) || !ReferenceEquals(timer, owner))
                    {
                        // Stale callback from a timer that was replaced or already finished.
                        return;
                    }

                    string current = (fdr.LabelOpData ?? string.Empty).Trim();
                    if (!String.Equals(current, token.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        // The field no longer holds our token (restored already, or the controller typed new text): leave it alone.
                        scratchpadRestoreTimers.Remove(key);
                        scratchpadRestoreAttempts.Remove(key);
                        timer.Dispose();
                        if (String.Equals(current, (original ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            lastTextScratchpads[key] = original ?? string.Empty;
                        }

                        return;
                    }

                    int attempts;
                    scratchpadRestoreAttempts.TryGetValue(key, out attempts);
                    attempts++;
                    scratchpadRestoreAttempts[key] = attempts;
                    if (attempts >= ScratchpadRestoreMaxAttempts)
                    {
                        scratchpadRestoreTimers.Remove(key);
                        scratchpadRestoreAttempts.Remove(key);
                        timer.Dispose();
                        finished = true;
                    }
                }

                fdr.LabelOpData = original ?? string.Empty;
                string restoreError;
                bool restored = TrySendScratchpad(fdr, out restoreError);
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("Restored EuroScope scratchpad " + key + " " + (original ?? string.Empty) + " sent=" + restored + " attemptsDone=" + finished);
                }

                if (!restored)
                {
                    PluginLog.Write("EuroScope scratchpad restore send failed " + key + " error=" + restoreError);
                }

                if (finished)
                {
                    lastTextScratchpads[key] = original ?? string.Empty;
                }
            }
            catch (Exception ex)
            {
                PluginLog.Write("EuroScope scratchpad restore exception " + key + " ex=" + ex);
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin EuroScope scratchpad restore failed: " + ex);
            }
        }

        private static string NormalizeEuroScopeSpeedToken(string speed)
        {
            string token = (speed ?? string.Empty).Trim().ToUpperInvariant();
            if (token.StartsWith("M.", StringComparison.Ordinal))
            {
                return "M" + token.Substring(2).PadLeft(2, '0');
            }

            if (token.StartsWith("M0.", StringComparison.Ordinal))
            {
                return "M" + token.Substring(3).PadLeft(2, '0');
            }

            if (token.StartsWith("M0", StringComparison.Ordinal))
            {
                return "M" + token.Substring(2).PadLeft(2, '0');
            }

            return token;
        }

        private static bool IsSpeedClearToken(string token)
        {
            if (String.IsNullOrWhiteSpace(token))
            {
                return true;
            }

            token = token.Trim().ToUpperInvariant();
            return String.Equals(token, "S00", StringComparison.Ordinal)
                || String.Equals(token, "S000", StringComparison.Ordinal)
                || String.Equals(token, "M00", StringComparison.Ordinal)
                || String.Equals(token, "M0.0", StringComparison.Ordinal)
                || String.Equals(token, "M.00", StringComparison.Ordinal)
                || IsZeroMachToken(token);
        }

        private static bool IsZeroMachToken(string token)
        {
            if (String.IsNullOrWhiteSpace(token) || token[0] != 'M')
            {
                return false;
            }

            string value = token.Substring(1).Replace(".", String.Empty);
            if (String.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] != '0')
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryNormalizeMachSpeedToken(string token, out string speed)
        {
            speed = null;
            if (String.IsNullOrWhiteSpace(token) || token[0] != 'M')
            {
                return false;
            }

            string value = token.Substring(1);
            if (value.StartsWith("0.", StringComparison.Ordinal))
            {
                value = value.Substring(2);
            }
            else if (value.StartsWith(".", StringComparison.Ordinal))
            {
                value = value.Substring(1);
            }

            while (value.Length > 2 && value[0] == '0')
            {
                value = value.Substring(1);
            }

            if (value.Length == 0 || value.Length > 2 || !IsAllDigits(value))
            {
                return false;
            }

            speed = "M." + value.PadLeft(2, '0');
            return true;
        }

        private static string NormalizeOutboundScratchpadToken(string token)
        {
            token = (token ?? string.Empty).Trim().ToUpperInvariant();
            if (String.Equals(token, "H00", StringComparison.Ordinal))
            {
                return token;
            }

            int number;
            if (token.Length >= 2 && token[0] == 'H' && Int32.TryParse(token.Substring(1), out number))
            {
                return "H" + NormalizeHeading(number).ToString();
            }

            return token;
        }

        private static bool TrySendScratchpad(FDP2.FDR fdr, out string error)
        {
            error = null;
            if (fdr == null)
            {
                error = "Null FDR";
                return false;
            }

            Exception lastException = null;
            foreach (string methodName in ScratchpadSendMethodNames)
            {
                if (TryInvokeNetworkMethod(methodName, fdr, out lastException))
                {
                    return true;
                }
            }

            error = lastException == null ? "No compatible Network send method found." : lastException.ToString();
            return false;
        }

        private static bool TryInvokeNetworkMethod(string methodName, FDP2.FDR fdr, out Exception lastException)
        {
            lastException = null;
            try
            {
                MethodInfo[] methods = typeof(Network).GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                foreach (MethodInfo method in methods)
                {
                    if (!String.Equals(method.Name, methodName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    ParameterInfo[] parameters = method.GetParameters();
                    if (parameters.Length != 1 || !parameters[0].ParameterType.IsAssignableFrom(typeof(FDP2.FDR)))
                    {
                        continue;
                    }

                    object target = null;
                    if (!method.IsStatic)
                    {
                        target = GetNetworkInstance();
                        if (target == null)
                        {
                            continue;
                        }
                    }

                    method.Invoke(target, new object[] { fdr });
                    return true;
                }
            }
            catch (TargetInvocationException ex)
            {
                lastException = ex.InnerException ?? ex;
                return false;
            }
            catch (Exception ex)
            {
                lastException = ex;
                return false;
            }

            return false;
        }

        private static object GetNetworkInstance()
        {
            BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (PropertyInfo property in typeof(Network).GetProperties(flags))
            {
                if (!typeof(Network).IsAssignableFrom(property.PropertyType) || property.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                try
                {
                    object value = property.GetValue(null, null);
                    if (value != null)
                    {
                        return value;
                    }
                }
                catch
                {
                }
            }

            foreach (FieldInfo field in typeof(Network).GetFields(flags))
            {
                if (!typeof(Network).IsAssignableFrom(field.FieldType))
                {
                    continue;
                }

                try
                {
                    object value = field.GetValue(null);
                    if (value != null)
                    {
                        return value;
                    }
                }
                catch
                {
                }
            }

            return null;
        }

        private static bool IsAllDigits(string value)
        {
            if (String.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                if (!Char.IsDigit(value[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private void ApplyBaseItem(CustomLabelItem item, string type, string text, Track track, FDP2.FDR fdr)
        {
            item.Type = type;
            item.Text = text;
            ApplyLabelColour(track, fdr, item);
            item.CustomBorderColour = null;
            item.Border = BorderFlags.None;
        }

        private void RefreshVisibleItems(Control control, FDP2.FDR fdr)
        {
            if (control == null || fdr == null)
            {
                return;
            }

            string target = GetCallsignKey(fdr);
            if (target == null)
            {
                return;
            }

            try
            {
                foreach (AssignmentHit hit in FindCustomLabelHits(control))
                {
                    FDP2.FDR hitFdr = GetTrackFdr(hit.Track, control);
                    if (!String.Equals(GetCallsignKey(hitFdr), target, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (hit.Item != null && String.Equals(hit.Item.Type, AssignmentItemTypes.Speed, StringComparison.Ordinal))
                    {
                        ApplySpeedItem(hit.Track, fdr, hit.Item);
                    }
                    else if (hit.Item != null && String.Equals(hit.Item.Type, AssignmentItemTypes.Heading, StringComparison.Ordinal))
                    {
                        ApplyHeadingItem(hit.Track, fdr, hit.Item);
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin visible item refresh failed: " + ex);
            }
        }

        private string GetSpeedToken(FDP2.FDR fdr)
        {
            AssignmentValue value;
            return TryGetAssignment(fdr, out value) ? value.Speed : null;
        }

        private AssignmentValue GetAssignmentValue(string key)
        {
            AssignmentValue value;
            assignments.TryGetValue(key, out value);
            return value;
        }

        private bool TryGetAssignment(FDP2.FDR fdr, out AssignmentValue value)
        {
            value = default(AssignmentValue);

            string key = GetCallsignKey(fdr);
            return key != null && assignments.TryGetValue(key, out value);
        }

        private static string GetCallsignKey(FDP2.FDR fdr)
        {
            if (fdr == null || String.IsNullOrWhiteSpace(fdr.Callsign))
            {
                return null;
            }

            return fdr.Callsign.Trim().ToUpperInvariant();
        }

        private static Point GetPopupLocation(Control control, SharpDxRectangleF itemArea)
        {
            if (control == null)
            {
                return Point.Empty;
            }

            int x = (int)Math.Round(itemArea.Left);
            int y = (int)Math.Round(itemArea.Bottom + 2);
            return control.PointToScreen(new Point(x, y));
        }

        private static bool ShouldUseMach(Track track, FDP2.FDR fdr)
        {
            RDP.RadarTrack radar = track == null ? null : track.GetRadarTrack();
            if (radar == null && fdr != null)
            {
                radar = fdr.CoupledTrack;
            }

            return radar != null && radar.CorrectedAltitude >= 20000;
        }

        private static void RequestRedraw(Control control)
        {
            if (control == null || control.IsDisposed || !control.IsHandleCreated)
            {
                return;
            }

            try
            {
                control.Invalidate();
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin redraw failed: " + ex);
            }
        }

        private void PrimeRouteCache(FDP2.FDR fdr)
        {
            string callsign = GetCallsignKey(fdr);
            if (callsign != null)
            {
                routeCache[callsign] = fdr.Route ?? string.Empty;
            }
        }

        private void ResetHeadingDrag()
        {
            if (activeControl != null)
            {
                activeControl.Capture = false;
                activeControl.Cursor = Cursors.Default;
            }

            headingCandidate = false;
            headingDragging = false;
            ClearActiveStateIfIdle();
        }

        private void ResetSpeedClick()
        {
            if (activeControl != null)
            {
                activeControl.Capture = false;
            }

            speedCandidate = false;
            ClearActiveStateIfIdle();
        }

        private void ClearActiveStateIfIdle()
        {
            if (headingCandidate || speedCandidate)
            {
                return;
            }

            activeControl = null;
            activeTrack = null;
            activeFdr = null;
            activeItemArea = SharpDxRectangleF.Empty;
            activeItem = null;
            activeDownPoint = Point.Empty;
        }

        private static bool ExceedsDragThreshold(Point a, Point b)
        {
            return Math.Abs(a.X - b.X) >= DragThresholdPixels || Math.Abs(a.Y - b.Y) >= DragThresholdPixels;
        }

        private static int SnapHeading(int heading)
        {
            return NormalizeHeading((int)(Math.Round(heading / (double)HeadingSnapDegrees, MidpointRounding.AwayFromZero) * HeadingSnapDegrees));
        }

        private static int NormalizeHeading(int heading)
        {
            int normalized = heading % 360;
            return normalized < 0 ? normalized + 360 : normalized;
        }

        private struct AssignmentHit
        {
            public static readonly AssignmentHit Empty = new AssignmentHit(null, SharpDxRectangleF.Empty, null);

            public AssignmentHit(Track track, SharpDxRectangleF area, CustomLabelItem item)
                : this(track, area, item, String.Empty)
            {
            }

            public AssignmentHit(Track track, SharpDxRectangleF area, CustomLabelItem item, string category)
            {
                Track = track;
                Area = area;
                Item = item;
                Category = category ?? String.Empty;
            }

            public Track Track { get; }

            public SharpDxRectangleF Area { get; }

            public CustomLabelItem Item { get; }

            public string Category { get; }
        }

        private struct AssignmentValue
        {
            public int? Heading;
            public string Speed;
        }
    }
}
