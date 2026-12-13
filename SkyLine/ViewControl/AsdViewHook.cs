using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using vatsys;
using DrawingPoint = System.Drawing.Point;
using SharpDxVector2 = SharpDX.Vector2;

namespace VatSys.ViewControlPlugin
{
    internal sealed class AsdViewHook : NativeWindow, IDisposable
    {
        private const int WmMouseMove = 0x0200;
        private const int WmLButtonDown = 0x0201;
        private const int WmLButtonUp = 0x0202;
        private const int WmRButtonDown = 0x0204;
        private const int WmRButtonUp = 0x0205;
        private const int WmMouseWheel = 0x020A;
        private const int WmKillFocus = 0x0008;
        private const int WmCaptureChanged = 0x0215;
        private const int MkLButton = 0x0001;
        private const int MkRButton = 0x0002;
        private const int MkControl = 0x0008;
        private const int DragThresholdPixels = 3;
        private const double ZoomInFactor = 0.85;
        private const double ZoomOutFactor = 1.15;
        private const double MinRange = 0.25; // matches the radar floor in ZoomPatch
        private const double MaxRange = 9999.0;

        private readonly Control control;
        private readonly Action<IntPtr> removeHook;
        private readonly Func<ViewControlMode> getMode;
        private readonly Type asdType;
        private readonly MethodInfo getRenderParamsMethod;
        private readonly MethodInfo convertScreenToLlMethod;
        private readonly MethodInfo setDisplayCenterMethod;
        private readonly MethodInfo setZoomMethod;
        private readonly MethodInfo getRangeMethod;
        private readonly FieldInfo rangeField;
        private readonly PropertyInfo screenCentreProperty;
        private readonly IntPtr assignedHandle;

        private MouseButtons dragButton;
        private ViewControlMode dragMode;
        private int dragWParam;
        private bool dragging;
        private DrawingPoint downPoint;
        private DrawingPoint lastPoint;

        public AsdViewHook(
            Control control,
            Action<IntPtr> removeHook,
            Func<ViewControlMode> getMode)
        {
            this.control = control ?? throw new ArgumentNullException(nameof(control));
            this.removeHook = removeHook ?? throw new ArgumentNullException(nameof(removeHook));
            this.getMode = getMode ?? throw new ArgumentNullException(nameof(getMode));
            asdType = control.GetType();
            getRenderParamsMethod = GetMethod("GetRenderParams", BindingFlags.Instance | BindingFlags.NonPublic);
            convertScreenToLlMethod = GetMethod("ConvertScreenToLL", BindingFlags.Instance | BindingFlags.Public);
            setDisplayCenterMethod = GetMethod("SetDisplayCenter", BindingFlags.Instance | BindingFlags.Public);
            setZoomMethod = GetMethod("SetZoom", BindingFlags.Instance | BindingFlags.Public);
            getRangeMethod = GetMethod("GetRange", BindingFlags.Instance | BindingFlags.Public);
            rangeField = asdType.GetField("range", BindingFlags.Instance | BindingFlags.NonPublic);

            Type renderParamsType = getRenderParamsMethod.ReturnType;
            screenCentreProperty = renderParamsType.GetProperty("ScreenCentre", BindingFlags.Instance | BindingFlags.Public);
            assignedHandle = control.Handle;
            AssignHandle(assignedHandle);
            control.HandleDestroyed += Control_HandleDestroyed;
            control.Disposed += Control_Disposed;
        }

        public void Dispose()
        {
            control.HandleDestroyed -= Control_HandleDestroyed;
            control.Disposed -= Control_Disposed;
            ReleaseHandle();
        }

        protected override void WndProc(ref Message m)
        {
            try
            {
                if (m.Msg == WmCaptureChanged || m.Msg == WmKillFocus)
                {
                    if (IsDragActive)
                    {
                        ResetDrag();
                    }

                    base.WndProc(ref m);
                    return;
                }

                ViewControlMode mode = getMode();
                if (mode == ViewControlMode.Off)
                {
                    if (IsDragActive)
                    {
                        ResetDrag();
                    }

                    base.WndProc(ref m);
                    return;
                }

                if (IsDragActive && mode != dragMode)
                {
                    ResetDrag();
                }

                switch (m.Msg)
                {
                    case WmLButtonDown:
                        if (mode == ViewControlMode.Skyline && IsControlDown(m.WParam))
                        {
                            BeginDrag(GetClientPoint(m.LParam), MouseButtons.Left, mode, m.WParam);
                            return;
                        }

                        break;

                    case WmRButtonDown:
                        if (mode == ViewControlMode.Classic)
                        {
                            BeginDrag(GetClientPoint(m.LParam), MouseButtons.Right, mode, m.WParam);
                            return;
                        }

                        break;

                    case WmMouseMove:
                        if (HandleMouseMove(m.WParam, GetClientPoint(m.LParam), mode))
                        {
                            return;
                        }

                        break;

                    case WmLButtonUp:
                        if (dragButton == MouseButtons.Left)
                        {
                            EndDrag(GetClientPoint(m.LParam));
                            return;
                        }

                        break;

                    case WmRButtonUp:
                        if (dragButton == MouseButtons.Right)
                        {
                            EndDrag(GetClientPoint(m.LParam));
                            return;
                        }

                        break;

                    case WmMouseWheel:
                        if (HandleMouseWheel(m.WParam, GetWheelClientPoint(m.LParam), mode))
                        {
                            return;
                        }

                        break;
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.ViewControlPlugin input hook failed: " + ex);
                ResetDrag();
            }

            base.WndProc(ref m);
        }

        private MethodInfo GetMethod(string name, BindingFlags flags)
        {
            MethodInfo method = asdType.GetMethod(name, flags);
            if (method == null)
            {
                throw new MissingMethodException(asdType.FullName, name);
            }

            return method;
        }

        private bool IsDragActive
        {
            get { return dragButton != MouseButtons.None; }
        }

        private void BeginDrag(DrawingPoint point, MouseButtons button, ViewControlMode mode, IntPtr wParam)
        {
            dragButton = button;
            dragMode = mode;
            dragWParam = (int)wParam;
            dragging = false;
            downPoint = point;
            lastPoint = point;
            control.Capture = true;
        }

        private bool HandleMouseMove(IntPtr wParam, DrawingPoint point, ViewControlMode mode)
        {
            if (!IsDragActive)
            {
                return false;
            }

            if (!IsDragButtonDown(wParam))
            {
                ResetDrag();
                return false;
            }

            if (dragButton == MouseButtons.Left && dragMode == ViewControlMode.Skyline && !IsControlDown(wParam))
            {
                ResetDrag();
                return false;
            }

            if (!dragging && ExceedsDragThreshold(point, downPoint))
            {
                dragging = true;
                control.Cursor = Cursors.SizeAll;
            }

            if (!dragging)
            {
                return true;
            }

            PanFromLastPoint(point);
            lastPoint = point;
            return true;
        }

        private void EndDrag(DrawingPoint point)
        {
            bool wasDragging = dragging;
            MouseButtons completedButton = dragButton;
            int completedWParam = dragWParam;
            ResetDrag();

            if (!wasDragging)
            {
                ForwardMouseClick(completedButton, point, completedWParam);
            }
        }

        private void ResetDrag()
        {
            dragButton = MouseButtons.None;
            dragMode = ViewControlMode.Classic;
            dragWParam = 0;
            dragging = false;
            control.Capture = false;
            control.Cursor = Cursors.Default;
        }

        private void PanFromLastPoint(DrawingPoint point)
        {
            if (point == lastPoint)
            {
                return;
            }

            object renderParams = GetRenderParams();
            Coordinate lastLocation = ConvertScreenToCoordinate(lastPoint, renderParams);
            Coordinate currentLocation = ConvertScreenToCoordinate(point, renderParams);
            Coordinate centre = GetScreenCentre(renderParams);

            double newLatitude = centre.Latitude + lastLocation.Latitude - currentLocation.Latitude;
            double newLongitude = centre.Longitude + lastLocation.Longitude - currentLocation.Longitude;
            SetDisplayCenter(new Coordinate(newLatitude, newLongitude));
        }

        private bool HandleMouseWheel(IntPtr wParam, DrawingPoint clientPoint, ViewControlMode mode)
        {
            if (mode == ViewControlMode.Skyline && !IsControlDown(wParam))
            {
                return false;
            }

            int delta = GetWheelDelta(wParam);
            if (delta == 0 || !control.ClientRectangle.Contains(clientPoint))
            {
                return false;
            }

            object beforeParams = GetRenderParams();
            Coordinate beforeCursorLocation = ConvertScreenToCoordinate(clientPoint, beforeParams);
            double currentRange = GetCurrentRange();
            double zoomFactor = delta > 0 ? ZoomInFactor : ZoomOutFactor;
            double targetRange = Clamp(currentRange * zoomFactor, MinRange, MaxRange);

            SetZoom(targetRange);
            object afterParams = GetRenderParams();
            Coordinate afterCursorLocation = ConvertScreenToCoordinate(clientPoint, afterParams);
            Coordinate afterCentre = GetScreenCentre(afterParams);

            double adjustedLatitude = afterCentre.Latitude + beforeCursorLocation.Latitude - afterCursorLocation.Latitude;
            double adjustedLongitude = afterCentre.Longitude + beforeCursorLocation.Longitude - afterCursorLocation.Longitude;
            SetDisplayCenter(new Coordinate(adjustedLatitude, adjustedLongitude));
            return true;
        }

        private object GetRenderParams()
        {
            return getRenderParamsMethod.Invoke(control, new object[] { false });
        }

        private double GetCurrentRange()
        {
            // GetRange() rounds to whole NM, so below ~4 NM a zoom step rounds back to where it started; read the exact range instead.
            object exact = rangeField?.GetValue(control);
            if (exact is double range && range > 0)
            {
                return range;
            }

            object value = getRangeMethod.Invoke(control, null);
            return Convert.ToDouble(value);
        }

        private Coordinate GetScreenCentre(object renderParams)
        {
            return (Coordinate)screenCentreProperty.GetValue(renderParams, null);
        }

        private Coordinate ConvertScreenToCoordinate(DrawingPoint point, object renderParams)
        {
            var vector = new SharpDxVector2(point.X, point.Y);
            return (Coordinate)convertScreenToLlMethod.Invoke(control, new[] { (object)vector, renderParams });
        }

        private void SetDisplayCenter(Coordinate coordinate)
        {
            setDisplayCenterMethod.Invoke(control, new object[] { coordinate, true, false });
        }

        private void SetZoom(double range)
        {
            setZoomMethod.Invoke(control, new object[] { range, true, true, true });
        }

        private static bool ExceedsDragThreshold(DrawingPoint a, DrawingPoint b)
        {
            return Math.Abs(a.X - b.X) >= DragThresholdPixels || Math.Abs(a.Y - b.Y) >= DragThresholdPixels;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }

        private DrawingPoint GetWheelClientPoint(IntPtr lParam)
        {
            DrawingPoint screenPoint = GetClientPoint(lParam);
            return control.PointToClient(screenPoint);
        }

        private static DrawingPoint GetClientPoint(IntPtr lParam)
        {
            int value = lParam.ToInt32();
            return new DrawingPoint(GetSignedLowWord(value), GetSignedHighWord(value));
        }

        private static int GetWheelDelta(IntPtr wParam)
        {
            return GetSignedHighWord(wParam.ToInt32());
        }

        private bool IsDragButtonDown(IntPtr wParam)
        {
            int value = (int)wParam;
            if (dragButton == MouseButtons.Left)
            {
                return (value & MkLButton) != 0;
            }

            if (dragButton == MouseButtons.Right)
            {
                return (value & MkRButton) != 0;
            }

            return false;
        }

        private static bool IsControlDown(IntPtr wParam)
        {
            return ((int)wParam & MkControl) != 0;
        }

        private void ForwardMouseClick(MouseButtons button, DrawingPoint point, int originalWParam)
        {
            if (button == MouseButtons.None)
            {
                return;
            }

            int downMessage = button == MouseButtons.Left ? WmLButtonDown : WmRButtonDown;
            int upMessage = button == MouseButtons.Left ? WmLButtonUp : WmRButtonUp;
            int buttonFlag = button == MouseButtons.Left ? MkLButton : MkRButton;
            int modifierFlags = originalWParam & ~MkRButton & ~MkLButton;
            IntPtr lParam = MakeLParam(point);
            Message down = Message.Create(assignedHandle, downMessage, new IntPtr(modifierFlags | buttonFlag), lParam);
            base.WndProc(ref down);

            Message up = Message.Create(assignedHandle, upMessage, new IntPtr(modifierFlags), lParam);
            base.WndProc(ref up);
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
