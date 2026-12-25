using System;
using System.Reflection;
using System.Windows.Forms;
using vatsys;

namespace VATNZPlugin
{
    // Keeps the profile's ASMGCS_TAXI_ALL map (taxiway codes) on the main radar at 20 NM or closer.
    internal sealed class GroundTaxiLabels
    {
        private const string MapName = "ASMGCS_TAXI_ALL";
        private const double MaxRangeNm = 20;
        private const BindingFlags AnyAccess = BindingFlags.Public | BindingFlags.NonPublic;

        private readonly Timer timer = new Timer { Interval = 500 };
        private bool? lastWanted;

        public GroundTaxiLabels()
        {
            timer.Tick += (s, e) => Tick();
            timer.Start();
        }

        private void Tick()
        {
            try
            {
                object form = typeof(MMI).GetField("MainForm", AnyAccess | BindingFlags.Static)?.GetValue(null);
                object asd = form?.GetType().GetField("ASD", AnyAccess | BindingFlags.Instance)?.GetValue(form);
                if (asd == null)
                {
                    return;
                }

                DisplayMaps.Map map = DisplayMaps.Maps?.Find(m => m.Name == MapName && string.IsNullOrEmpty(m.Folder));
                if (map == null)
                {
                    return;
                }

                Type type = asd.GetType();
                object rangeValue = type.GetField("range", AnyAccess | BindingFlags.Instance)?.GetValue(asd);
                if (!(rangeValue is double range) || range <= 0)
                {
                    return;
                }

                bool wanted = range <= MaxRangeNm;
                // Forced on inside 20 NM; switched off once on leaving, so a manual tick further out sticks.
                if (!wanted && lastWanted == false)
                {
                    return;
                }

                lastWanted = wanted;
                bool visible = (bool)type.GetMethod("IsMapVisible").Invoke(asd, new object[] { map });
                if (visible != wanted)
                {
                    type.GetMethod("SetMapVisible").Invoke(asd, new object[] { map, wanted });
                }
            }
            catch
            {
                // A missing map or a vatSys change must never take the radar down.
            }
        }
    }
}
