using System;
using System.ComponentModel.Composition;
using System.Windows.Forms;
using vatsys;
using vatsys.Plugin;

namespace VatSys.ViewControlPlugin
{
    internal sealed class ViewControlPlugin : IPlugin
    {
        private static readonly ViewControlPluginBootstrap Bootstrap = new ViewControlPluginBootstrap();
        private bool menuRegistered;
        private ToolStripMenuItem modeMenuItem;
        private ToolStripMenuItem classicModeMenuItem;
        private ToolStripMenuItem skylineModeMenuItem;
        private ToolStripMenuItem offModeMenuItem;
        private CustomToolStripMenuItem customMenuItem;

        public ViewControlPlugin()
        {
            Bootstrap.Start();
            EnsureMenuRegistered();
        }

        public string Name => "VATNZ SkyLine View Control";

        public void OnFDRUpdate(FDP2.FDR updated)
        {
            EnsureMenuRegistered();
        }

        public void OnRadarTrackUpdate(RDP.RadarTrack updated)
        {
            EnsureMenuRegistered();
        }

        private void EnsureMenuRegistered()
        {
            if (menuRegistered)
            {
                return;
            }

            menuRegistered = true;
            try
            {
                MMI.InvokeOnGUI(delegate
                {
                    if (modeMenuItem == null)
                    {
                        modeMenuItem = new ToolStripMenuItem("VATNZ SkyLine Controls");
                        classicModeMenuItem = CreateModeMenuItem("Classic: right-drag + wheel", ViewControlMode.Classic);
                        skylineModeMenuItem = CreateModeMenuItem("SkyLine: Ctrl + left-drag/wheel", ViewControlMode.Skyline);
                        offModeMenuItem = CreateModeMenuItem("Off: base vatSys", ViewControlMode.Off);

                        modeMenuItem.DropDownItems.Add(classicModeMenuItem);
                        modeMenuItem.DropDownItems.Add(skylineModeMenuItem);
                        modeMenuItem.DropDownItems.Add(offModeMenuItem);
                        RefreshModeMenuChecks();
                    }

                    if (customMenuItem == null)
                    {
                        customMenuItem = new CustomToolStripMenuItem(
                            CustomToolStripMenuItemWindowType.Main,
                            CustomToolStripMenuItemCategory.Settings,
                            modeMenuItem);
                    }

                    MMI.AddCustomMenuItem(customMenuItem);
                });
            }
            catch
            {
                menuRegistered = false;
            }
        }

        private ToolStripMenuItem CreateModeMenuItem(string text, ViewControlMode mode)
        {
            var item = new ToolStripMenuItem(text)
            {
                CheckOnClick = false,
                Tag = mode
            };

            item.Click += ModeMenuItem_Click;
            return item;
        }

        private void ModeMenuItem_Click(object sender, EventArgs e)
        {
            var item = sender as ToolStripMenuItem;
            if (item == null || !(item.Tag is ViewControlMode))
            {
                return;
            }

            Bootstrap.Mode = (ViewControlMode)item.Tag;
            RefreshModeMenuChecks();
        }

        private void RefreshModeMenuChecks()
        {
            if (classicModeMenuItem != null)
            {
                classicModeMenuItem.Checked = Bootstrap.Mode == ViewControlMode.Classic;
            }

            if (skylineModeMenuItem != null)
            {
                skylineModeMenuItem.Checked = Bootstrap.Mode == ViewControlMode.Skyline;
            }

            if (offModeMenuItem != null)
            {
                offModeMenuItem.Checked = Bootstrap.Mode == ViewControlMode.Off;
            }
        }
    }
}
