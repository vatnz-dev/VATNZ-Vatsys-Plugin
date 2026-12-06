using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using vatsys;
using Timer = System.Threading.Timer;

namespace VatSys.SkyLineAssignmentsPlugin
{
    internal sealed class AssignmentPluginBootstrap
    {
        private readonly Dictionary<IntPtr, AssignmentAsdHook> hooks = new Dictionary<IntPtr, AssignmentAsdHook>();
        private readonly AssignmentController assignments = new AssignmentController();
        private readonly Timer scanTimer;
        private readonly HashSet<string> loggedControlTypes = new HashSet<string>(StringComparer.Ordinal);
        private bool started;

        public AssignmentController Assignments => assignments;

        public AssignmentPluginBootstrap()
        {
            scanTimer = new Timer(ScanTimer_Tick, null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        }

        public void Start()
        {
            if (started)
            {
                return;
            }

            started = true;
            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("Bootstrap started");
            }

            scanTimer.Change(0, 750);
        }

        public void OnFdrUpdate(vatsys.FDP2.FDR fdr)
        {
            if (assignments.OnFdrUpdate(fdr))
            {
                RefreshHookedDisplays();
            }
        }

        private void ScanTimer_Tick(object state)
        {
            try
            {
                MMI.InvokeOnGUI(ScanOpenForms);
            }
            catch (Exception ex)
            {
                PluginLog.Write("Scan timer GUI invoke failed: " + ex.Message);
                ScanOpenForms();
            }
        }

        private void ScanOpenForms()
        {
            try
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("ScanOpenForms count=" + Application.OpenForms.Count);
                }

                foreach (Form form in Application.OpenForms)
                {
                    HookDisplayControls(form);
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VatSys.SkyLineAssignmentsPlugin scan failed: " + ex);
            }
        }

        private void HookDisplayControls(Control root)
        {
            if (root == null)
            {
                return;
            }

            LogCandidateControl(root);

            if (IsAsdControl(root) && root.IsHandleCreated && !hooks.ContainsKey(root.Handle))
            {
                TryHookControl(root, "controls");
            }

            foreach (Control child in root.Controls)
            {
                HookDisplayControls(child);
            }
        }

        private static bool IsAsdControl(Control control)
        {
            Type type = control.GetType();
            if (type.FullName == "vatsys.ASDControlDX" || type.Name == "ASDControlDX")
            {
                return true;
            }

            return HasMethod(type, "GetRenderParams")
                && HasMethod(type, "ConvertScreenToLL")
                && HasMethod(type, "ConvertLLToScreen")
                && HasMethod(type, "GetLabelOrientation")
                && HasField(type, "clickSpots");
        }

        private void LogCandidateControl(Control control)
        {
            Type type = control.GetType();
            string name = type.FullName ?? type.Name;
            if (!loggedControlTypes.Add(name))
            {
                return;
            }

            if (name.IndexOf("ASD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Radar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Direct", StringComparison.OrdinalIgnoreCase) >= 0 ||
                HasMethod(type, "ConvertScreenToLL") ||
                HasField(type, "clickSpots"))
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("Control candidate type=" + name + " handle=" + control.Handle + " children=" + control.Controls.Count);
                }
            }
        }

        private void TryHookControl(Control control, string source)
        {
            try
            {
                var hook = new AssignmentAsdHook(control, RemoveHook, assignments);
                hooks[control.Handle] = hook;
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("Hooked ASDControlDX from " + source + " handle=" + control.Handle);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Write("Hook ASDControlDX failed from " + source + " type=" + control.GetType().FullName + " error=" + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static bool HasMethod(Type type, string name)
        {
            return type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
        }

        private static bool HasField(Type type, string name)
        {
            return type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
        }

        private void RemoveHook(IntPtr handle)
        {
            AssignmentAsdHook hook;
            if (hooks.TryGetValue(handle, out hook))
            {
                hooks.Remove(handle);
                hook.Dispose();
            }
        }

        public void RefreshHookedDisplays()
        {
            foreach (AssignmentAsdHook hook in hooks.Values)
            {
                hook.RefreshDisplay();
            }
        }

    }
}
