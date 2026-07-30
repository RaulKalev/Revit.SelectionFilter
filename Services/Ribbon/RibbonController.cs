using Autodesk.Revit.UI;
using SelectionFilter.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SelectionFilter.Services.Ribbon
{
    /// <summary>
    /// Builds and maintains the "Selection Filter" pulldown on the RK Tools tab.
    ///
    /// Revit only lets an add-in add ribbon items during OnStartup, so the dropdown is built
    /// with a fixed pool of <see cref="FilterStore.MaxRibbonSlots"/> push buttons. Each slot
    /// maps to one saved filter by position; unused slots are hidden. Renaming, adding or
    /// deleting a filter in the configuration window therefore updates the dropdown
    /// immediately, with no Revit restart.
    /// </summary>
    public class RibbonController
    {
        /// <summary>
        /// Revit derives the AdWindows ribbon item id from this name, so the Modify tab
        /// injector uses it to locate the button.
        /// </summary>
        public const string PulldownName = "RKSelectionFilterPulldown";

        private const string PulldownText = "Selection\nFilter";

        private readonly Services.Core.ILogger _logger;
        private readonly List<PushButton> _slotButtons = new List<PushButton>();

        private PulldownButton _pulldown;
        private PushButton _pickButton;
        private PushButton _trimButton;
        private PushButton _clearButton;

        /// <summary>Filter ids in slot order, so a slot click resolves to the right filter.</summary>
        private readonly List<string> _slotFilterIds = new List<string>();

        public RibbonController(Services.Core.ILogger logger)
        {
            _logger = logger;
        }

        /// <summary>Creates the pulldown and its items. Must be called from OnStartup.</summary>
        public void Build(RibbonPanel panel, string assemblyPath, string iconUri)
        {
            var pulldownData = new PulldownButtonData(PulldownName, PulldownText)
            {
                ToolTip = "Predefined selection filters",
                LongDescription =
                    "Restrict what can be selected in the model to a saved set of categories, " +
                    "families, types and parameter conditions.\n\n" +
                    "Pick a filter to switch it on — anything that does not match is dropped " +
                    "from the selection as you select. Pick it again to switch it off."
            };

            _pulldown = panel.AddItem(pulldownData) as PulldownButton;
            if (_pulldown == null)
            {
                _logger?.Error("Failed to create the Selection Filter pulldown button.");
                return;
            }

            TrySetImage(_pulldown, iconUri);

            AddItem(_pulldown, "RKSF_Configure", "Configure Filters…",
                    typeof(Commands.ConfigureFiltersCommand), assemblyPath,
                    "Create, edit and reorder the saved selection filters.");

            _pulldown.AddSeparator();

            // Slot pool: named once at startup, retitled and shown/hidden as filters change.
            // The pool can never exceed the number of slot command classes that exist.
            int slotCount = Math.Min(FilterStore.MaxRibbonSlots, Commands.FilterSlotCommands.Count);
            for (int i = 0; i < slotCount; i++)
            {
                var type = Commands.FilterSlotCommands.GetSlotType(i);
                var button = AddItem(_pulldown, $"RKSF_Slot{i:D2}", $"Filter {i + 1}",
                                     type, assemblyPath, null);
                if (button != null) _slotButtons.Add(button);
            }

            _pulldown.AddSeparator();

            _pickButton = AddItem(_pulldown, "RKSF_Pick", "Pick With Active Filter",
                                  typeof(Commands.PickWithFilterCommand), assemblyPath,
                                  "Start a Revit pick session in which only elements matching the " +
                                  "active filter can be picked.");

            _trimButton = AddItem(_pulldown, "RKSF_Trim", "Trim Current Selection",
                                  typeof(Commands.TrimSelectionCommand), assemblyPath,
                                  "Remove everything that does not match the active filter from " +
                                  "the current selection.");

            _clearButton = AddItem(_pulldown, "RKSF_Clear", "Turn Filter Off",
                                   typeof(Commands.ClearFilterCommand), assemblyPath,
                                   "Stop filtering and allow anything to be selected again.");

            Refresh();
        }

        /// <summary>
        /// Re-reads the saved filters and updates every slot's text, tooltip and visibility.
        /// Safe to call repeatedly; it is invoked after the config window saves and after the
        /// active filter changes.
        /// </summary>
        public void Refresh()
        {
            if (_pulldown == null) return;

            try
            {
                var filters = FilterStore.GetRibbonFilters();
                var active = App.ActiveFilterService?.ActiveFilter;

                _slotFilterIds.Clear();

                for (int i = 0; i < _slotButtons.Count; i++)
                {
                    var button = _slotButtons[i];

                    if (i < filters.Count)
                    {
                        var filter = filters[i];
                        _slotFilterIds.Add(filter.Id);

                        bool isActive = active != null && active.Id == filter.Id;

                        button.ItemText = (isActive ? "● " : "    ") + filter.Name;
                        button.ToolTip = filter.Describe();
                        button.LongDescription = isActive
                            ? "This filter is active. Choose it again to switch it off."
                            : "Choose to switch this filter on.";
                        button.Visible = true;
                        button.Enabled = true;
                    }
                    else
                    {
                        _slotFilterIds.Add(null);
                        button.Visible = false;
                    }
                }

                bool hasActive = active != null;
                if (_pickButton != null) _pickButton.Enabled = hasActive;
                if (_trimButton != null) _trimButton.Enabled = hasActive;
                if (_clearButton != null) _clearButton.Enabled = hasActive;

                _pulldown.ToolTip = hasActive
                    ? $"Active filter: {active.Name}"
                    : "Predefined selection filters";

                if (filters.Count == 0)
                {
                    _pulldown.ToolTip = "No filters saved yet — use Configure Filters…";
                }
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to refresh the Selection Filter ribbon", ex);
            }
        }

        /// <summary>Activates the filter sitting in the given slot, toggling it off if already active.</summary>
        public void ActivateSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _slotFilterIds.Count) return;

            var id = _slotFilterIds[slotIndex];
            if (string.IsNullOrEmpty(id)) return;

            var filter = FilterStore.GetById(id);
            if (filter == null)
            {
                // The config changed underneath us; resync and give up on this click.
                FilterStore.Reload();
                Refresh();
                return;
            }

            App.ActiveFilterService?.Activate(filter);
        }

        #region Helpers

        private PushButton AddItem(PulldownButton parent, string name, string text,
                                   Type commandType, string assemblyPath, string tooltip)
        {
            try
            {
                var data = new PushButtonData(name, text, assemblyPath, commandType.FullName);
                if (!string.IsNullOrEmpty(tooltip)) data.ToolTip = tooltip;
                return parent.AddPushButton(data) as PushButton;
            }
            catch (Exception ex)
            {
                _logger?.Error($"Failed to add ribbon item {name}", ex);
                return null;
            }
        }

        private void TrySetImage(PulldownButton button, string iconUri)
        {
            if (string.IsNullOrEmpty(iconUri)) return;

            try
            {
                // Revit has not created a WPF Application by the time OnStartup runs, so the
                // "pack" URI scheme may still be unregistered. Touching PackUriHelper forces
                // WindowsBase to register it before the BitmapImage is resolved.
                var _ = System.IO.Packaging.PackUriHelper.UriSchemePack;

                var image = LoadIconNormalised(iconUri);

                button.LargeImage = image;
                button.Image = image;
            }
            catch (Exception ex)
            {
                // A missing icon must never stop the ribbon from being built.
                _logger?.Error($"Failed to load ribbon icon {iconUri}", ex);
            }
        }

        /// <summary>
        /// Loads an icon and re-stamps it at 96 DPI.
        ///
        /// WPF sizes a bitmap from its DPI metadata rather than its pixel count, so a 32x32
        /// asset saved at 600 DPI renders about 5 units wide and looks tiny on the ribbon.
        /// Copying the pixels into a new 96 DPI source keeps the artwork identical while
        /// making the on-screen size depend only on the pixel dimensions.
        /// </summary>
        private static System.Windows.Media.ImageSource LoadIconNormalised(string iconUri)
        {
            var frame = System.Windows.Media.Imaging.BitmapFrame.Create(
                new Uri(iconUri, UriKind.Absolute),
                System.Windows.Media.Imaging.BitmapCreateOptions.None,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);

            const double TargetDpi = 96.0;
            if (Math.Abs(frame.DpiX - TargetDpi) < 0.5 && Math.Abs(frame.DpiY - TargetDpi) < 0.5)
            {
                frame.Freeze();
                return frame;
            }

            var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);

            int stride = converted.PixelWidth * 4;
            var pixels = new byte[stride * converted.PixelHeight];
            converted.CopyPixels(pixels, stride, 0);

            var normalised = System.Windows.Media.Imaging.BitmapSource.Create(
                converted.PixelWidth, converted.PixelHeight,
                TargetDpi, TargetDpi,
                System.Windows.Media.PixelFormats.Bgra32, null, pixels, stride);

            normalised.Freeze();
            return normalised;
        }

        #endregion
    }
}
