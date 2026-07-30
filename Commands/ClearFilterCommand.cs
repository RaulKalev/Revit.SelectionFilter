using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;

namespace SelectionFilter.Commands
{
    /// <summary>Turns the active filter off so selection behaves normally again.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class ClearFilterCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                App.CaptureUiApplication(commandData?.Application);
                App.ActiveFilterService?.Deactivate();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                App.Logger?.Error("Clear filter failed", ex);
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}
