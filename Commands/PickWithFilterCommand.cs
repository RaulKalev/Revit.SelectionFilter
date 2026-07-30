using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using SelectionFilter.Services.Filtering;
using System;
using System.Linq;

namespace SelectionFilter.Commands
{
    /// <summary>
    /// Starts a Revit pick session constrained by the active filter. Non-matching elements
    /// are greyed out and cannot be picked, which is the native Revit way of filtering a
    /// selection. Picked elements are left selected when the session ends.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class PickWithFilterCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                App.CaptureUiApplication(commandData?.Application);

                var service = App.ActiveFilterService;
                if (service?.ActiveFilter == null)
                {
                    TaskDialog.Show("Selection Filter",
                        "No filter is active.\n\nChoose a filter from the Selection Filter dropdown first.");
                    return Result.Cancelled;
                }

                var uiDoc = commandData.Application.ActiveUIDocument;
                if (uiDoc == null) return Result.Cancelled;

                var adapter = new RevitSelectionFilterAdapter(service.Matcher);
                var references = uiDoc.Selection.PickObjects(
                    ObjectType.Element,
                    adapter,
                    $"Pick {service.ActiveFilter.Name} — only matching elements are selectable");

                if (references == null || references.Count == 0) return Result.Cancelled;

                var ids = references.Select(r => r.ElementId).ToList();
                uiDoc.Selection.SetElementIds(ids);

                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                // Escape during the pick is a normal way to finish.
                return Result.Cancelled;
            }
            catch (Exception ex)
            {
                App.Logger?.Error("Pick with filter failed", ex);
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}
