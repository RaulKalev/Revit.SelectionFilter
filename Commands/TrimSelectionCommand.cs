using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;

namespace SelectionFilter.Commands
{
    /// <summary>
    /// Strips everything that does not match the active filter out of the current selection.
    /// Useful after a plain window-select, and as a manual fallback if live trimming is not
    /// wanted for a particular pick.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class TrimSelectionCommand : IExternalCommand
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
                int removed = service.TrimCurrentSelection(uiDoc);

                if (removed < 0)
                {
                    TaskDialog.Show("Selection Filter", "The current selection could not be trimmed.");
                    return Result.Failed;
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                App.Logger?.Error("Trim selection failed", ex);
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}
