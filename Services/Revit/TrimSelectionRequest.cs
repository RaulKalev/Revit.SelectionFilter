using Autodesk.Revit.UI;
using System;

namespace SelectionFilter.Services.Revit
{
    /// <summary>
    /// Applies the active filter to whatever is currently selected.
    ///
    /// Raised from the modeless configuration window, which has no Revit API context of its
    /// own, so that switching a filter on there immediately trims a selection the user had
    /// already made rather than waiting for the next selection change.
    /// </summary>
    public class TrimSelectionRequest : IExternalEventRequest
    {
        private readonly Action<int> _onCompleted;

        public TrimSelectionRequest(Action<int> onCompleted = null)
        {
            _onCompleted = onCompleted;
        }

        public void Execute(UIApplication app)
        {
            int removed = App.ActiveFilterService?.TrimCurrentSelection(app?.ActiveUIDocument) ?? -1;
            _onCompleted?.Invoke(removed);
        }
    }
}
