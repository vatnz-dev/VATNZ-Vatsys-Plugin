using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;
using VatSys.SkyLineCommon;

namespace VatSys.ViewControlPlugin
{
    internal enum ViewControlMode
    {
        Classic,
        Skyline,
        Off
    }

    internal sealed class ViewControlPluginBootstrap
    {
        private readonly Dictionary<IntPtr, AsdViewHook> hooks = new Dictionary<IntPtr, AsdViewHook>();
        private readonly Timer scanTimer;
        private ViewControlMode mode;
        private bool started;

        public ViewControlMode Mode
        {
            get { return mode; }
            set
            {
                if (mode == value)
                {
                    return;
                }

                mode = value;
                SkyLinePluginSettings.SetControlMode(ToSettingsValue(mode));
            }
        }

        public ViewControlPluginBootstrap()
        {
            mode = ParseMode(SkyLinePluginSettings.Load().controlMode);
            scanTimer = new Timer { Interval = 750 };
            scanTimer.Tick += ScanTimer_Tick;
        }

        public void Start()
        {
            if (started)
            {
                return;
            }

            started = true;
            scanTimer.Start();
            ScanOpenForms();
        }

        private void ScanTimer_Tick(object sender, EventArgs e)
        {
            ScanOpenForms();
        }

        private void ScanOpenForms()
        {
            try
            {
                foreach (Form form in Application.OpenForms)
                {
                    HookDisplayControls(form);
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.ViewControlPlugin scan failed: " + ex);
            }
        }

        private void HookDisplayControls(Control root)
        {
            if (root == null)
            {
                return;
            }

            if (IsAsdControl(root) && root.IsHandleCreated && !hooks.ContainsKey(root.Handle))
            {
                var hook = new AsdViewHook(root, RemoveHook, () => Mode);
                hooks[root.Handle] = hook;
            }

            foreach (Control child in root.Controls)
            {
                HookDisplayControls(child);
            }
        }

        private static bool IsAsdControl(Control control)
        {
            Type type = control.GetType();
            return type.FullName == "vatsys.ASDControlDX";
        }

        private static ViewControlMode ParseMode(string value)
        {
            if (String.Equals(value, "skyline", StringComparison.OrdinalIgnoreCase))
            {
                return ViewControlMode.Skyline;
            }

            if (String.Equals(value, "off", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(value, "none", StringComparison.OrdinalIgnoreCase))
            {
                return ViewControlMode.Off;
            }

            return ViewControlMode.Classic;
        }

        private static string ToSettingsValue(ViewControlMode value)
        {
            if (value == ViewControlMode.Skyline)
            {
                return "skyline";
            }

            if (value == ViewControlMode.Off)
            {
                return "none";
            }

            return "classic";
        }

        private void RemoveHook(IntPtr handle)
        {
            if (hooks.TryGetValue(handle, out AsdViewHook hook))
            {
                hooks.Remove(handle);
                hook.Dispose();
            }
        }
    }
}
