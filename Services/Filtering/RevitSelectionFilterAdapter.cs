using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace SelectionFilter.Services.Filtering
{
    /// <summary>
    /// Bridges an <see cref="ElementMatcher"/> into Revit's pick-session API so that
    /// non-matching elements are greyed out and unpickable during PickObjects.
    /// </summary>
    public class RevitSelectionFilterAdapter : ISelectionFilter
    {
        private readonly ElementMatcher _matcher;

        public RevitSelectionFilterAdapter(ElementMatcher matcher)
        {
            _matcher = matcher;
        }

        public bool AllowElement(Element elem) => _matcher?.Matches(elem) ?? true;

        // Sub-element references (faces, edges) are never offered; the tool selects whole elements.
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
