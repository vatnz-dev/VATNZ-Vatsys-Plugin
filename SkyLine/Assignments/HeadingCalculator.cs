using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;
using vatsys;

namespace VatSys.SkyLineAssignmentsPlugin
{
    internal static class HeadingCalculator
    {
        private static readonly object FieldCacheLock = new object();
        private static readonly Dictionary<Type, FieldInfo> DisplayPositionFields = new Dictionary<Type, FieldInfo>();

        public static double CalculateDisplayHeading(Coordinate from, Coordinate to, Control displayControl)
        {
            return NormalizeHeading(Conversions.CalculateTrack(from, to) + GetDisplayMagneticVariation(displayControl));
        }

        private static double GetDisplayMagneticVariation(Control displayControl)
        {
            LogicalPositions.Position position = GetDisplayPosition(displayControl);
            return position == null ? 0.0 : position.MagneticVariation;
        }

        private static LogicalPositions.Position GetDisplayPosition(Control displayControl)
        {
            if (displayControl == null)
            {
                return null;
            }

            FieldInfo field = GetDisplayPositionField(displayControl.GetType());
            return field == null ? null : field.GetValue(displayControl) as LogicalPositions.Position;
        }

        private static FieldInfo GetDisplayPositionField(Type controlType)
        {
            lock (FieldCacheLock)
            {
                FieldInfo field;
                if (DisplayPositionFields.TryGetValue(controlType, out field))
                {
                    return field;
                }

                for (Type current = controlType; current != null && field == null; current = current.BaseType)
                {
                    field = current.GetField("displayPosition", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                }

                DisplayPositionFields[controlType] = field;
                return field;
            }
        }

        private static double NormalizeHeading(double heading)
        {
            double normalized = heading % 360.0;
            return normalized < 0.0 ? normalized + 360.0 : normalized;
        }
    }
}
