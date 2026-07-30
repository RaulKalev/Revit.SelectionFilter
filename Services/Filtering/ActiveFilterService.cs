using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using SelectionFilter.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SelectionFilter.Services.Filtering
{
    /// <summary>
    /// Owns the currently active filter and enforces it live.
    ///
    /// Revit exposes no API to restrict what the user is allowed to pick globally, so the
    /// filter is enforced by trimming: <c>UIApplication.SelectionChanged</c> fires whenever
    /// the selection changes, the non-matching ids are computed there, and the corrected
    /// selection is written back from an Idling callback — the event itself is a read-only
    /// context and cannot modify the selection.
    ///
    /// Writing the selection raises SelectionChanged again, so the ids just applied are
    /// remembered and an identical follow-up notification is ignored to avoid a feedback loop.
    /// </summary>
    public sealed class ActiveFilterService
    {
        private readonly Services.Core.ILogger _logger;

        private UIApplication _uiApp;
        private SelectionFilterDefinition _activeFilter;
        private ElementMatcher _matcher;

        private bool _isAttached;
        private bool _isApplyPending;
        private bool _isApplying;

        private Document _pendingDocument;
        private List<ElementId> _pendingAllowed;
        private HashSet<long> _lastApplied = new HashSet<long>();

        public ActiveFilterService(Services.Core.ILogger logger)
        {
            _logger = logger;
        }

        /// <summary>Raised whenever the active filter changes, so the ribbon can update its labels.</summary>
        public event Action ActiveFilterChanged;

        public SelectionFilterDefinition ActiveFilter => _activeFilter;

        public bool IsActive => _activeFilter != null;

        /// <summary>Matcher for the active filter, or null when nothing is active.</summary>
        public ElementMatcher Matcher => _matcher;

        /// <summary>
        /// Supplies the UIApplication captured at startup. Required before any filter can be
        /// activated, because SelectionChanged only exists on UIApplication.
        /// </summary>
        public void Initialize(UIApplication uiApp)
        {
            _uiApp = uiApp;
        }

        /// <summary>
        /// Makes a filter active and starts trimming selections. Activating the filter that is
        /// already active turns it off, so a ribbon entry behaves as a toggle.
        /// </summary>
        public void Activate(SelectionFilterDefinition filter)
        {
            if (filter == null)
            {
                Deactivate();
                return;
            }

            if (_activeFilter != null && _activeFilter.Id == filter.Id)
            {
                Deactivate();
                return;
            }

            SetActive(filter);
        }

        /// <summary>
        /// Makes a filter active without the toggle behaviour, rebuilding the matcher from its
        /// current contents. Used after the configuration window saves, so edits to the filter
        /// that is already enforcing selection take effect immediately.
        /// </summary>
        public void SetActive(SelectionFilterDefinition filter)
        {
            if (filter == null)
            {
                Deactivate();
                return;
            }

            _activeFilter = filter;
            _matcher = new ElementMatcher(filter);
            _lastApplied.Clear();

            Attach();
            _logger?.Info($"Selection filter active: {filter.Name}");
            ActiveFilterChanged?.Invoke();
        }

        /// <summary>Turns the active filter off and stops listening for selection changes.</summary>
        public void Deactivate()
        {
            if (_activeFilter == null && !_isAttached) return;

            _activeFilter = null;
            _matcher = null;
            _lastApplied.Clear();
            Detach();

            _logger?.Info("Selection filter cleared.");
            ActiveFilterChanged?.Invoke();
        }

        /// <summary>
        /// Applies the active filter to whatever is currently selected. Used by the
        /// "Trim Current Selection" entry and after a filter is edited while active.
        /// Returns the number of elements removed, or -1 if nothing could be done.
        /// </summary>
        public int TrimCurrentSelection(UIDocument uiDoc)
        {
            if (_matcher == null || uiDoc == null) return -1;

            try
            {
                var current = uiDoc.Selection.GetElementIds();
                if (current == null || current.Count == 0) return 0;

                var doc = uiDoc.Document;
                var allowed = current.Where(id => _matcher.Matches(doc.GetElement(id))).ToList();

                int removed = current.Count - allowed.Count;
                if (removed > 0) ApplySelection(uiDoc, allowed);
                return removed;
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to trim current selection", ex);
                return -1;
            }
        }

        #region Event wiring

        private void Attach()
        {
            if (_isAttached || _uiApp == null) return;

            try
            {
                _uiApp.SelectionChanged += OnSelectionChanged;
                _isAttached = true;
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to subscribe to SelectionChanged", ex);
            }
        }

        private void Detach()
        {
            if (!_isAttached || _uiApp == null) return;

            try
            {
                _uiApp.SelectionChanged -= OnSelectionChanged;
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to unsubscribe from SelectionChanged", ex);
            }
            finally
            {
                _isAttached = false;
            }
        }

        /// <summary>Detaches every handler; called on shutdown.</summary>
        public void Shutdown()
        {
            Detach();
            if (_isApplyPending && _uiApp != null)
            {
                try { _uiApp.Idling -= OnIdlingApply; } catch { }
                _isApplyPending = false;
            }
        }

        #endregion

        #region Selection trimming

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isApplying || _matcher == null) return;

            try
            {
                var ids = e.GetSelectedElements();
                if (ids == null || ids.Count == 0)
                {
                    _lastApplied.Clear();
                    return;
                }

                // Ignore the echo of our own write-back.
                if (IsSameAsLastApplied(ids)) return;

                var doc = e.GetDocument();
                if (doc == null) return;

                var allowed = new List<ElementId>(ids.Count);
                bool removedAny = false;

                foreach (var id in ids)
                {
                    if (_matcher.Matches(doc.GetElement(id))) allowed.Add(id);
                    else removedAny = true;
                }

                if (!removedAny)
                {
                    RememberApplied(allowed);
                    return;
                }

                _pendingDocument = doc;
                _pendingAllowed = allowed;
                QueueApply();
            }
            catch (Exception ex)
            {
                _logger?.Error("SelectionChanged handling failed", ex);
            }
        }

        /// <summary>
        /// The selection cannot be modified inside SelectionChanged, so the corrected
        /// selection is written on the next Idling tick.
        /// </summary>
        private void QueueApply()
        {
            if (_isApplyPending || _uiApp == null) return;

            try
            {
                _uiApp.Idling += OnIdlingApply;
                _isApplyPending = true;
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to queue selection trim", ex);
            }
        }

        private void OnIdlingApply(object sender, IdlingEventArgs e)
        {
            try { _uiApp.Idling -= OnIdlingApply; } catch { }
            _isApplyPending = false;

            var allowed = _pendingAllowed;
            var doc = _pendingDocument;
            _pendingAllowed = null;
            _pendingDocument = null;

            if (allowed == null) return;

            try
            {
                var uiDoc = (sender as UIApplication)?.ActiveUIDocument ?? _uiApp?.ActiveUIDocument;
                if (uiDoc == null) return;

                // The user may have switched documents between the event and this callback.
                if (doc != null && !doc.Equals(uiDoc.Document)) return;

                ApplySelection(uiDoc, allowed);
            }
            catch (Exception ex)
            {
                _logger?.Error("Failed to apply trimmed selection", ex);
            }
        }

        private void ApplySelection(UIDocument uiDoc, List<ElementId> allowed)
        {
            _isApplying = true;
            try
            {
                uiDoc.Selection.SetElementIds(allowed);
                RememberApplied(allowed);
            }
            finally
            {
                _isApplying = false;
            }
        }

        private void RememberApplied(ICollection<ElementId> ids)
        {
            _lastApplied = new HashSet<long>(ids.Select(CategoryUtils.IdValue));
        }

        private bool IsSameAsLastApplied(ICollection<ElementId> ids)
        {
            if (_lastApplied.Count != ids.Count) return false;
            return ids.All(id => _lastApplied.Contains(CategoryUtils.IdValue(id)));
        }

        #endregion
    }
}
