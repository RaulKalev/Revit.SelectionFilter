using System;
using System.Collections.Specialized;
using System.Linq;
using AdWin = Autodesk.Windows;

namespace SelectionFilter.Services.Ribbon
{
    /// <summary>
    /// Moves the Selection Filter pulldown onto Revit's Modify tab.
    ///
    /// The supported Revit API can only add panels to the Add-Ins and Analyze tabs
    /// (<c>Autodesk.Revit.UI.Tab</c> has exactly those two members), so the Modify tab has to
    /// be reached through the <c>Autodesk.Windows</c> (AdWindows) ribbon model that Revit's UI
    /// is actually built on. This is the long-standing community technique demonstrated by
    /// Jeremy Tammik's ModifyTabButton sample.
    ///
    /// Two details make it work:
    ///
    ///  * The contextual "Modify | Category" tab shown while elements are selected is the same
    ///    tab (<c>Id == "Modify"</c>) with its panel collection rebuilt, not a separate tab.
    ///    Watching <c>Panels.CollectionChanged</c> and re-adding the panel keeps the button
    ///    present across selection changes.
    ///
    ///  * The button is *moved* rather than recreated. The AdWindows item produced by the
    ///    Revit API keeps its command binding, so clicks still reach the add-in's
    ///    IExternalCommands and none of Tammik's UIElementActivated/Idling relay is needed.
    ///
    /// AdWindows is not a supported API. Every step is therefore defensive: any failure leaves
    /// the pulldown exactly where the Revit API put it, on the RK Tools tab.
    /// </summary>
    public class ModifyTabInjector
    {
        private const string ModifyTabId = "Modify";

        private readonly Services.Core.ILogger _logger;

        private AdWin.RibbonPanel _panel;
        private AdWin.RibbonTab _modifyTab;
        private AdWin.RibbonItem _item;
        private bool _isReasserting;

        public ModifyTabInjector(Services.Core.ILogger logger)
        {
            _logger = logger;
        }

        /// <summary>True once the pulldown is showing on the Modify tab.</summary>
        public bool IsInjected { get; private set; }

        /// <summary>
        /// Moves the ribbon item with the given Revit button name onto the Modify tab.
        /// </summary>
        /// <param name="buttonName">
        /// The name passed to PulldownButtonData. Revit builds the AdWindows item id from it,
        /// so it is matched as a suffix rather than assuming a fixed id format.
        /// </param>
        /// <param name="panelTitle">Title shown on the Modify tab panel.</param>
        /// <returns>True when the move succeeded.</returns>
        public bool TryInject(string buttonName, string panelTitle)
        {
            try
            {
                var ribbon = AdWin.ComponentManager.Ribbon;
                if (ribbon == null)
                {
                    _logger?.Warning("AdWindows ribbon is not available; leaving the button on RK Tools.");
                    return false;
                }

                _modifyTab = ribbon.Tabs.FirstOrDefault(t => t.Id == ModifyTabId);
                if (_modifyTab == null)
                {
                    _logger?.Warning("Modify tab not found; leaving the button on RK Tools.");
                    return false;
                }

                if (!TryFindItem(ribbon, buttonName, out var item, out var currentSource))
                {
                    _logger?.Warning($"Ribbon item '{buttonName}' not found in the AdWindows ribbon.");
                    return false;
                }

                _item = item;

                var source = new AdWin.RibbonPanelSource
                {
                    Title = panelTitle,
                    Id = "RKSelectionFilterModifyPanelSource"
                };
                source.Items.Add(item);
                ApplyLargeLayout();

                _panel = new AdWin.RibbonPanel
                {
                    Source = source,
                    Id = "RKSelectionFilterModifyPanel"
                };

                _modifyTab.Panels.Add(_panel);

                // Remove from the RK Tools panel only after the new home exists, so a failure
                // above can never leave the button with no home at all.
                currentSource?.Items.Remove(item);

                _modifyTab.Panels.CollectionChanged += OnModifyPanelsChanged;

                IsInjected = true;
                _logger?.Info("Selection Filter pulldown moved to the Modify tab.");
                return true;
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to move the pulldown to the Modify tab", ex);
                return false;
            }
        }

        /// <summary>
        /// Revit rebuilds the Modify tab's panels when the selection changes, which can drop
        /// the custom panel. Re-add it whenever that happens.
        /// </summary>
        private void OnModifyPanelsChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (_isReasserting || _panel == null || _modifyTab == null) return;

            try
            {
                _isReasserting = true;

                if (!_modifyTab.Panels.Contains(_panel))
                    _modifyTab.Panels.Add(_panel);

                _panel.IsVisible = true;

                // Rebuilding the tab can reset the item back to the small layout.
                ApplyLargeLayout();
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to re-assert the Modify tab panel", ex);
            }
            finally
            {
                _isReasserting = false;
            }
        }

        /// <summary>
        /// Forces the moved item to render as a large button.
        ///
        /// Revit sizes the item when it builds the button, but re-parenting it into a custom
        /// panel drops that: the item falls back to Standard, which draws the 16x16
        /// <c>Image</c> slot instead of the 32x32 <c>LargeImage</c> and looks tiny.
        /// </summary>
        private void ApplyLargeLayout()
        {
            if (_item == null) return;

            try
            {
                _item.Size = AdWin.RibbonItemSize.Large;
                _item.ShowImage = true;
                _item.ShowText = true;
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to apply the large ribbon layout", ex);
            }
        }

        /// <summary>
        /// Locates an AdWindows ribbon item by matching the tail of its generated id against
        /// the Revit button name, and reports the panel source currently holding it.
        /// </summary>
        private static bool TryFindItem(AdWin.RibbonControl ribbon, string buttonName,
                                        out AdWin.RibbonItem item, out AdWin.RibbonPanelSource source)
        {
            item = null;
            source = null;

            foreach (var tab in ribbon.Tabs)
            {
                foreach (var panel in tab.Panels)
                {
                    var panelSource = panel.Source;
                    if (panelSource?.Items == null) continue;

                    foreach (var candidate in panelSource.Items)
                    {
                        var id = candidate?.Id;
                        if (string.IsNullOrEmpty(id)) continue;

                        if (id.EndsWith(buttonName, StringComparison.Ordinal))
                        {
                            item = candidate;
                            source = panelSource;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        /// <summary>Detaches handlers and removes the panel. Called on shutdown.</summary>
        public void Remove()
        {
            try
            {
                if (_modifyTab != null)
                    _modifyTab.Panels.CollectionChanged -= OnModifyPanelsChanged;

                if (_modifyTab != null && _panel != null && _modifyTab.Panels.Contains(_panel))
                    _modifyTab.Panels.Remove(_panel);
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to remove the Modify tab panel", ex);
            }
            finally
            {
                _panel = null;
                _modifyTab = null;
                _item = null;
                IsInjected = false;
            }
        }
    }
}
