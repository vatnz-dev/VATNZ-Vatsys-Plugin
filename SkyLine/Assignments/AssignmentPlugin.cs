using System;
using System.ComponentModel.Composition;
using System.Windows.Forms;
using vatsys;
using vatsys.Plugin;

namespace VatSys.SkyLineAssignmentsPlugin
{
    internal sealed class AssignmentPlugin : IPlugin, ILabelPlugin
    {
        private static readonly AssignmentPluginBootstrap Bootstrap = new AssignmentPluginBootstrap();
        private bool menuRegistered;
        private ToolStripMenuItem loggingMenuItem;
        private CustomToolStripMenuItem customMenuItem;

        public AssignmentPlugin()
        {
            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("AssignmentPlugin constructed");
            }

            Bootstrap.Start();
            EnsureMenuRegistered();
        }

        public string Name => "VATNZ SkyLine Assignments";

        public void OnFDRUpdate(FDP2.FDR updated)
        {
            EnsureMenuRegistered();
            Bootstrap.OnFdrUpdate(updated);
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
                    if (loggingMenuItem == null)
                    {
                        loggingMenuItem = new ToolStripMenuItem("VATNZ SkyLine debug logging")
                        {
                            CheckOnClick = false
                        };
                        loggingMenuItem.Click += LoggingMenuItem_Click;
                    }

                    RefreshLoggingMenu();

                    if (customMenuItem == null)
                    {
                        customMenuItem = new CustomToolStripMenuItem(
                            CustomToolStripMenuItemWindowType.Main,
                            CustomToolStripMenuItemCategory.Settings,
                            loggingMenuItem);
                    }

                    MMI.AddCustomMenuItem(customMenuItem);
                });
            }
            catch
            {
                menuRegistered = false;
            }
        }

        private void LoggingMenuItem_Click(object sender, EventArgs e)
        {
            PluginLog.SetDebugEnabled(!PluginLog.DebugEnabled);
            RefreshLoggingMenu();
        }

        private void RefreshLoggingMenu()
        {
            if (loggingMenuItem != null)
            {
                loggingMenuItem.Checked = PluginLog.DebugEnabled;
            }
        }

        public CustomLabelItem GetCustomLabelItem(string itemType, Track track, FDP2.FDR flightDataRecord, RDP.RadarTrack radarTrack)
        {
            Bootstrap.Assignments.ObserveScratchpad(flightDataRecord);

            if (IsAssignmentItem(itemType))
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("GetCustomLabelItem " + itemType + " callsign=" + (flightDataRecord?.Callsign ?? "<null>") + " havePermission=" + (flightDataRecord?.HavePermission.ToString() ?? "<null>"));
                }

                if (IsGroundLabelContext(track, flightDataRecord, radarTrack))
                {
                    if (PluginLog.DebugEnabled)
                    {
                        PluginLog.Write("GetCustomLabelItem suppressed on ground " + itemType + " callsign=" + (flightDataRecord?.Callsign ?? "<null>"));
                    }

                    return null;
                }
            }

            if (itemType == AssignmentItemTypes.Heading)
            {
                return CreateHeadingItem(track, flightDataRecord);
            }

            if (itemType == AssignmentItemTypes.Speed)
            {
                return CreateSpeedItem(track, flightDataRecord);
            }

            if (itemType == AssignmentItemTypes.GroundSpeed)
            {
                return CreateGroundSpeedItem(track, flightDataRecord, radarTrack);
            }

            if (itemType == AssignmentItemTypes.AssignedSquawk)
            {
                return CreateAssignedSquawkItem(track, flightDataRecord, radarTrack);
            }

            if (itemType == AssignmentItemTypes.Star)
            {
                return CreateStarItem(track, flightDataRecord);
            }

            return null;
        }

        public CustomColour SelectASDTrackColour(Track track)
        {
            return null;
        }

        public CustomColour SelectGroundTrackColour(Track track)
        {
            return null;
        }

        private static bool IsAssignmentItem(string itemType)
        {
            return itemType == AssignmentItemTypes.Heading
                || itemType == AssignmentItemTypes.Speed
                || itemType == AssignmentItemTypes.GroundSpeed
                || itemType == AssignmentItemTypes.AssignedSquawk
                || itemType == AssignmentItemTypes.Star;
        }

        private static bool IsGroundLabelContext(Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
        {
            RDP.RadarTrack radar = ResolveRadarTrack(track, fdr, radarTrack);
            if (radar != null && radar.OnGround)
            {
                return true;
            }

            if (track == null || fdr == null)
            {
                return false;
            }

            FDP2.FDR normalFdr = track.GetFDR(false);
            FDP2.FDR asmgcsFdr = track.GetFDR(true);
            return asmgcsFdr != null
                && ReferenceEquals(fdr, asmgcsFdr)
                && !ReferenceEquals(fdr, normalFdr);
        }

        private static CustomLabelItem CreateHeadingItem(Track track, FDP2.FDR fdr)
        {
            var item = CreateTextItem(AssignmentItemTypes.Heading, Bootstrap.Assignments.GetHeadingText(fdr), track, fdr);
            Bootstrap.Assignments.ApplyHeadingItem(track, fdr, item);
            item.OnMouseClick = args =>
            {
                if (args.Button == CustomLabelItemMouseButton.Right)
                {
                    if (PluginLog.DebugEnabled)
                    {
                        PluginLog.Write("Heading label right click " + (fdr?.Callsign ?? "<null>"));
                    }

                    if (Bootstrap.Assignments.ClearHeading(fdr))
                    {
                        Bootstrap.Assignments.ApplyHeadingItem(args.Track, fdr, args.Item);
                        Bootstrap.RefreshHookedDisplays();
                    }

                    args.Handled = true;
                    return;
                }

                if (args.Button == CustomLabelItemMouseButton.Left)
                {
                    if (PluginLog.DebugEnabled)
                    {
                        PluginLog.Write("Heading label left click " + (fdr?.Callsign ?? "<null>") + " handled for drag-only");
                    }

                    // Heading assignment is drag-only; keep simple left-clicks from falling through to vatSys.
                    args.Handled = true;
                    return;
                }

                args.Handled = true;
            };
            return item;
        }

        private static CustomLabelItem CreateSpeedItem(Track track, FDP2.FDR fdr)
        {
            var item = CreateTextItem(AssignmentItemTypes.Speed, Bootstrap.Assignments.GetSpeedText(fdr), track, fdr);
            Bootstrap.Assignments.ApplySpeedItem(track, fdr, item);

            item.OnMouseClick = args =>
            {
                if (args.Button == CustomLabelItemMouseButton.Right)
                {
                    if (PluginLog.DebugEnabled)
                    {
                        PluginLog.Write("Speed label right click " + (fdr?.Callsign ?? "<null>"));
                    }

                    if (Bootstrap.Assignments.ClearSpeed(fdr, args.Track, args.Item))
                    {
                        Bootstrap.RefreshHookedDisplays();
                    }

                    args.Handled = true;
                    return;
                }

                if (args.Button == CustomLabelItemMouseButton.Left)
                {
                    if (PluginLog.DebugEnabled)
                    {
                        PluginLog.Write("Speed label click " + (fdr?.Callsign ?? "<null>") + " button=" + args.Button);
                    }

                    if (Bootstrap.Assignments.AssignSpeedFromLabel(fdr, args.Track, args.Item, System.Windows.Forms.Cursor.Position))
                    {
                        Bootstrap.RefreshHookedDisplays();
                    }

                    args.Handled = true;
                    return;
                }

                args.Handled = true;
            };
            return item;
        }

        private static CustomLabelItem CreateAssignedSquawkItem(Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
        {
            var item = CreateTextItem(AssignmentItemTypes.AssignedSquawk, GetSquawkText(track, fdr, radarTrack), track, fdr);
            if (IsAssignedSquawkMismatch(track, fdr, radarTrack))
            {
                item.ForeColourIdentity = Colours.Identities.Custom;
                item.CustomForeColour = new CustomColour(255, 230, 0);
            }

            item.OnMouseClick = args =>
            {
                if (args.Button == CustomLabelItemMouseButton.Right)
                {
                    if (PluginLog.DebugEnabled)
                    {
                        PluginLog.Write("Assigned squawk right click " + (fdr?.Callsign ?? "<null>"));
                    }

                    if (AssignSquawkFromLabel(fdr, args.Track, System.Windows.Forms.Cursor.Position))
                    {
                        Bootstrap.RefreshHookedDisplays();
                    }
                }

                args.Handled = true;
            };

            return item;
        }

        private static CustomLabelItem CreateGroundSpeedItem(Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
        {
            var item = new CustomLabelItem
            {
                Type = AssignmentItemTypes.GroundSpeed,
                Text = GetGroundSpeedText(track, fdr, radarTrack),
                Border = BorderFlags.None
            };

            Bootstrap.Assignments.ApplyLabelColour(track, fdr, item);
            return item;
        }

        private static CustomLabelItem CreateStarItem(Track track, FDP2.FDR fdr)
        {
            return CreateTextItem(AssignmentItemTypes.Star, GetStarText(fdr), track, fdr);
        }

        private static CustomLabelItem CreateTextItem(string type, string text, Track track, FDP2.FDR fdr)
        {
            var item = new CustomLabelItem
            {
                Type = type,
                Text = text,
                Border = BorderFlags.None
            };

            Bootstrap.Assignments.ApplyLabelColour(track, fdr, item);
            return item;
        }

        private static string GetStarText(FDP2.FDR fdr)
        {
            string name = fdr?.STAR?.Name;
            if (String.IsNullOrWhiteSpace(name) && fdr != null && fdr.SID == null)
            {
                name = fdr.SIDSTARString;
            }

            return String.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim().ToUpperInvariant() + " ";
        }

        private static string GetSquawkText(Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
        {
            if (!TryGetAssignedSquawk(fdr, out int assigned))
            {
                return string.Empty;
            }

            if (TryGetActualSquawk(track, fdr, radarTrack, out int actual) && actual != assigned)
            {
                return FormatSquawkCode(actual);
            }

            return FormatSquawkCode(assigned);
        }

        private static bool AssignSquawkFromLabel(FDP2.FDR fdr, Track track, System.Drawing.Point popupLocation)
        {
            if (fdr == null)
            {
                return false;
            }

            if (fdr.AssignedSSRCode > 0)
            {
                if (PluginLog.DebugEnabled)
                {
                    PluginLog.Write("Assigned squawk unchanged " + fdr.Callsign + " already=" + FormatSquawkCode(fdr.AssignedSSRCode));
                }

                return false;
            }

            int assigned = SquawkAssignment.AssignCode(fdr);
            if (assigned > 0)
            {
                fdr.AssignedSSRCode = assigned;
            }

            if (PluginLog.DebugEnabled)
            {
                PluginLog.Write("Assigned squawk auto " + fdr.Callsign + " " + FormatSquawkCode(fdr.AssignedSSRCode));
            }

            return fdr.AssignedSSRCode > 0;
        }

        private static bool IsAssignedSquawkMismatch(Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
        {
            if (!TryGetAssignedSquawk(fdr, out int assigned))
            {
                return false;
            }

            if (!TryGetActualSquawk(track, fdr, radarTrack, out int actual))
            {
                return false;
            }

            return actual != assigned && !IsEmergencySquawk(actual);
        }

        private static bool TryGetAssignedSquawk(FDP2.FDR fdr, out int assigned)
        {
            assigned = fdr == null ? 0 : fdr.AssignedSSRCode;
            return assigned > 0;
        }

        private static bool TryGetActualSquawk(Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack, out int actual)
        {
            RDP.RadarTrack radar = ResolveRadarTrack(track, fdr, radarTrack);
            actual = radar?.ActualAircraft == null ? 0 : radar.ActualAircraft.TransponderCode;
            return actual > 0;
        }

        private static string FormatSquawkCode(int code)
        {
            if (code <= 0)
            {
                return string.Empty;
            }

            return Convert.ToString(code, 8).PadLeft(4, '0');
        }

        private static bool IsEmergencySquawk(int code)
        {
            return code == Convert.ToInt32("7600", 8) || code == Convert.ToInt32("7700", 8);
        }

        private static string GetGroundSpeedText(Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
        {
            RDP.RadarTrack radar = ResolveRadarTrack(track, fdr, radarTrack);
            if (radar == null)
            {
                return string.Empty;
            }

            int groundSpeed = Math.Max(0, (int)Math.Round(radar.GroundSpeed));
            return groundSpeed.ToString("D3");
        }

        private static RDP.RadarTrack ResolveRadarTrack(Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
        {
            RDP.RadarTrack radar = radarTrack;
            if (radar == null && track != null)
            {
                radar = track.GetRadarTrack();
            }

            if (radar == null && fdr != null)
            {
                radar = fdr.CoupledTrack;
            }

            return radar;
        }
    }
}
