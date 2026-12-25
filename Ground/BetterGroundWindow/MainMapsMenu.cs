using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using vatsys;

namespace BetterGroundWindow
{
    /// <summary>
    /// Adds a "Ground Maps" submenu to the main window's Maps menu, listing the
    /// profile's ground maps (runways, taxiways, aprons, ...) that vatSys only
    /// offers in Ground windows. Clicking an item toggles the map on the main ASD
    /// exactly like vatSys' own map items do.
    ///
    /// The map is deliberately NOT stored in the item's Tag. When the Maps menu
    /// opens, vatSys (MainForm.ExpandMapMenuItems) walks every submenu and calls
    /// ShowDropDown on any folder holding a Tag'd map that is visible. For our
    /// nested folders that popped the airport lists open on their own, floating
    /// away from the (closed) Ground Maps list.
    ///
    /// The Tag must still be null or a DisplayMaps.Map: on every position change
    /// MainForm.SetPosition (CheckChildrenMaps) casts each leaf item's Tag to
    /// DisplayMaps.Map, and any other object there crashes vatSys. So the Tag is
    /// left null and the map is kept in <see cref="itemMaps"/> instead.
    /// </summary>
    internal static class MainMapsMenu
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private const string MenuName = "betterGroundMainGroundMaps";

        public static bool Attached { get; private set; }

        /// <summary>Ground map for each of our menu items (their Tag stays null).</summary>
        private static readonly System.Collections.Generic.Dictionary<ToolStripMenuItem, DisplayMaps.Map> itemMaps =
            new System.Collections.Generic.Dictionary<ToolStripMenuItem, DisplayMaps.Map>();

        /// <summary>
        /// Builds the submenu once MainForm and its Maps menu exist. vatSys loads
        /// plugins before it fills the Maps menu, so this is retried from the scan
        /// timer until it succeeds.
        /// </summary>
        public static void TryAttach()
        {
            if (Attached)
            {
                return;
            }

            Form main = VatSysMain.Form;
            if (main == null || main.IsDisposed || !main.IsHandleCreated)
            {
                return;
            }

            Attach(main);
        }

        /// <summary>Adds the submenu to a form shaped like vatSys' MainForm.</summary>
        internal static void Attach(Form main)
        {
            Type type = main.GetType();
            ToolStripMenuItem maps = type.GetField("mapsToolStripMenuItem", PrivateInstance)?.GetValue(main) as ToolStripMenuItem;
            if (maps == null || maps.DropDownItems.Count == 0)
            {
                return; // Maps menu not built yet (or not recognised).
            }

            Attached = true;
            if (maps.DropDownItems.ContainsKey(MenuName))
            {
                return;
            }

            DisplayMaps.Map[] groundMaps = DisplayMaps.Maps.Where(m => m.Category == DisplayMaps.MapCategories.Ground).ToArray();
            if (groundMaps.Length == 0)
            {
                return;
            }

            // The main ASD itself: maps are toggled on it directly, and check marks
            // are refreshed from it (maps can also be made visible by
            // MainAsdGroundMaps or reset by a position change).
            Control asd = type.GetField("ASD", PrivateInstance)?.GetValue(main) as Control;
            MethodInfo isVisible = asd?.GetType().GetMethod("IsMapVisible", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(DisplayMaps.Map) }, null);
            MethodInfo setVisible = asd?.GetType().GetMethod("SetMapVisible", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(DisplayMaps.Map), typeof(bool) }, null);
            if (asd == null || setVisible == null)
            {
                return;
            }

            EventHandler click = (s, e) =>
            {
                ToolStripMenuItem item = (ToolStripMenuItem)s;
                if (itemMaps.TryGetValue(item, out DisplayMaps.Map map) && !asd.IsDisposed)
                {
                    item.Checked = !item.Checked;
                    setVisible.Invoke(asd, new object[] { map, item.Checked });
                }
            };
            EventHandler syncChecks = (s, e) =>
            {
                if (asd == null || isVisible == null || asd.IsDisposed)
                {
                    return;
                }

                foreach (ToolStripMenuItem item in ((ToolStripMenuItem)s).DropDownItems.OfType<ToolStripMenuItem>())
                {
                    if (itemMaps.TryGetValue(item, out DisplayMaps.Map map))
                    {
                        item.Checked = (bool)isVisible.Invoke(asd, new object[] { map });
                    }
                }
            };

            ToolStripMenuItem root = new ToolStripMenuItem("Ground Maps") { Name = MenuName };
            Prepare(root, maps);
            root.DropDownOpening += syncChecks;

            // When the Ground Maps list (or the whole Maps menu) closes, take
            // every airport submenu down with it so none are left on screen.
            root.DropDown.Closed += (s, e) => CloseChildren(root);
            maps.DropDown.Closed += (s, e) =>
            {
                if (root.DropDown.Visible)
                {
                    root.DropDown.Close(ToolStripDropDownCloseReason.CloseCalled);
                }

                CloseChildren(root);
            };

            // Same layout as the Ground window's Maps menu: one submenu per folder
            // (usually the airport). No separators: vatSys' map menu code casts
            // every child of a folder to ToolStripMenuItem.
            foreach (string folder in groundMaps.Select(m => m.Folder ?? "").Distinct().OrderBy(f => f))
            {
                ToolStripItemCollection target = root.DropDownItems;
                if (folder != "")
                {
                    ToolStripMenuItem sub = new ToolStripMenuItem(folder);
                    Prepare(sub, maps);
                    sub.DropDownOpening += syncChecks;
                    root.DropDownItems.Add(sub);
                    target = sub.DropDownItems;
                }

                foreach (DisplayMaps.Map map in groundMaps.Where(m => (m.Folder ?? "") == folder).OrderBy(m => m.Name))
                {
                    ToolStripMenuItem item = new ToolStripMenuItem(map.Name); // Tag stays null (see class remarks)
                    itemMaps[item] = map;
                    item.Click += click;
                    target.Add(item);
                }
            }

            maps.DropDownItems.Add(root);
        }

        /// <summary>
        /// Match the Maps menu's check-mark margin, and keep the list open only
        /// when a map is clicked. vatSys' own MapsDropDown_Closing handler is not
        /// used here: on these submenus it also blocked the close that happens
        /// when you hover to another airport, so every submenu you passed over
        /// stayed on screen.
        /// </summary>
        private static void Prepare(ToolStripMenuItem item, ToolStripMenuItem maps)
        {
            if (maps.DropDown is ToolStripDropDownMenu source && item.DropDown is ToolStripDropDownMenu target)
            {
                target.ShowImageMargin = source.ShowImageMargin;
                target.ShowCheckMargin = source.ShowCheckMargin;
            }

            item.DropDown.Closing += KeepOpenOnMapClick;
        }

        private static void KeepOpenOnMapClick(object sender, ToolStripDropDownClosingEventArgs e)
        {
            if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
            {
                e.Cancel = true;
            }
        }

        private static void CloseChildren(ToolStripMenuItem parent)
        {
            foreach (ToolStripMenuItem child in parent.DropDownItems.OfType<ToolStripMenuItem>())
            {
                if (child.HasDropDownItems && child.DropDown.Visible)
                {
                    CloseChildren(child);
                    child.DropDown.Close(ToolStripDropDownCloseReason.CloseCalled);
                }
            }
        }
    }
}
