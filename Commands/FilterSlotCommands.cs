using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;

namespace SelectionFilter.Commands
{
    /// <summary>
    /// Shared behaviour for the ribbon slot buttons. A PushButtonData must name a concrete
    /// command class, so the dropdown is backed by a fixed pool of thin subclasses that
    /// differ only in the slot they represent.
    /// </summary>
    public abstract class FilterSlotCommandBase : IExternalCommand
    {
        protected abstract int SlotIndex { get; }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                App.CaptureUiApplication(commandData?.Application);
                App.RibbonController?.ActivateSlot(SlotIndex);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                App.Logger?.Error($"Filter slot {SlotIndex} failed", ex);
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    /// <summary>Maps a slot index to its command type when the ribbon is built.</summary>
    public static class FilterSlotCommands
    {
        private static readonly Type[] SlotTypes =
        {
            typeof(FilterSlot00Command), typeof(FilterSlot01Command), typeof(FilterSlot02Command),
            typeof(FilterSlot03Command), typeof(FilterSlot04Command), typeof(FilterSlot05Command),
            typeof(FilterSlot06Command), typeof(FilterSlot07Command), typeof(FilterSlot08Command),
            typeof(FilterSlot09Command), typeof(FilterSlot10Command), typeof(FilterSlot11Command),
            typeof(FilterSlot12Command), typeof(FilterSlot13Command), typeof(FilterSlot14Command),
            typeof(FilterSlot15Command), typeof(FilterSlot16Command), typeof(FilterSlot17Command),
            typeof(FilterSlot18Command), typeof(FilterSlot19Command)
        };

        public static int Count => SlotTypes.Length;

        public static Type GetSlotType(int index) => SlotTypes[index];
    }

    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot00Command : FilterSlotCommandBase { protected override int SlotIndex => 0; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot01Command : FilterSlotCommandBase { protected override int SlotIndex => 1; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot02Command : FilterSlotCommandBase { protected override int SlotIndex => 2; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot03Command : FilterSlotCommandBase { protected override int SlotIndex => 3; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot04Command : FilterSlotCommandBase { protected override int SlotIndex => 4; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot05Command : FilterSlotCommandBase { protected override int SlotIndex => 5; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot06Command : FilterSlotCommandBase { protected override int SlotIndex => 6; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot07Command : FilterSlotCommandBase { protected override int SlotIndex => 7; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot08Command : FilterSlotCommandBase { protected override int SlotIndex => 8; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot09Command : FilterSlotCommandBase { protected override int SlotIndex => 9; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot10Command : FilterSlotCommandBase { protected override int SlotIndex => 10; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot11Command : FilterSlotCommandBase { protected override int SlotIndex => 11; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot12Command : FilterSlotCommandBase { protected override int SlotIndex => 12; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot13Command : FilterSlotCommandBase { protected override int SlotIndex => 13; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot14Command : FilterSlotCommandBase { protected override int SlotIndex => 14; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot15Command : FilterSlotCommandBase { protected override int SlotIndex => 15; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot16Command : FilterSlotCommandBase { protected override int SlotIndex => 16; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot17Command : FilterSlotCommandBase { protected override int SlotIndex => 17; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot18Command : FilterSlotCommandBase { protected override int SlotIndex => 18; }
    [Transaction(TransactionMode.ReadOnly)] public class FilterSlot19Command : FilterSlotCommandBase { protected override int SlotIndex => 19; }
}
