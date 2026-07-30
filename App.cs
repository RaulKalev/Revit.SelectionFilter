using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using ricaun.Revit.UI;
using SelectionFilter.Models;
using System;
using System.IO;
using System.Reflection;

namespace SelectionFilter
{
    [AppLoader]
    public class App : IExternalApplication
    {
        public static Services.Revit.RevitExternalEventService ExternalEventService { get; private set; }
        public static Services.Core.SessionLogger Logger { get; private set; }
        public static Services.Filtering.ActiveFilterService ActiveFilterService { get; private set; }
        public static Services.Ribbon.RibbonController RibbonController { get; private set; }
        public static Services.Ribbon.ModifyTabInjector ModifyTabInjector { get; private set; }

        /// <summary>
        /// The live UIApplication. Revit hands add-ins a UIControlledApplication at startup, but
        /// SelectionChanged only exists on UIApplication, so it is captured from the first
        /// Idling tick and refreshed whenever a command runs.
        /// </summary>
        public static UIApplication UiApplication { get; private set; }

        private RibbonPanel ribbonPanel;

        private static readonly string CrashLogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RK Tools", "SelectionFilter", "crash.log");

        public Result OnStartup(UIControlledApplication application)
        {
            Logger = new Services.Core.SessionLogger();
            ExternalEventService = new Services.Revit.RevitExternalEventService(Logger);
            ActiveFilterService = new Services.Filtering.ActiveFilterService(Logger);
            RibbonController = new Services.Ribbon.RibbonController(Logger);
            ModifyTabInjector = new Services.Ribbon.ModifyTabInjector(Logger);

            // Crash diagnostics
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                LogCrash("AppDomain.UnhandledException", e.ExceptionObject as Exception);
            };

            if (System.Windows.Application.Current != null)
            {
                System.Windows.Application.Current.DispatcherUnhandledException += (s, e) =>
                {
                    LogCrash("Dispatcher.UnhandledException", e.Exception);
                    e.Handled = true;
                };
            }

            string tabName = "RK Tools";
            try { application.CreateRibbonTab(tabName); } catch { }

            ribbonPanel = application.CreateOrSelectPanel(tabName, "Tools");

            // Asset names state the theme they are FOR, not the colour of the glyph:
            // "Dark - " is the icon used while Revit is in dark mode. (This is the opposite
            // of the naming convention used by the Connections add-in.)
            string iconName;
            try
            {
                iconName = UIThemeManager.CurrentTheme == UITheme.Dark
                    ? "Dark%20-%20SelectionFilter.tiff"
                    : "Light%20-%20SelectionFilter.tiff";
            }
            catch
            {
                iconName = "SelectionFilter.tiff";
            }

            RibbonController.Build(
                ribbonPanel,
                Assembly.GetExecutingAssembly().Location,
                $"pack://application:,,,/SelectionFilter;component/Assets/{iconName}");

            // Keep the dropdown labels in sync with the saved list and the active filter.
            FilterStore.FiltersChanged += RibbonController.Refresh;
            ActiveFilterService.ActiveFilterChanged += RibbonController.Refresh;

            // Grab a UIApplication as soon as Revit is idle so a filter can be activated
            // before the user has run any command. The Modify tab is also moved into place
            // there, because Revit has not finished building its ribbon during OnStartup.
            application.Idling += OnFirstIdling;

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            try
            {
                FilterStore.FiltersChanged -= RibbonController.Refresh;
                if (ActiveFilterService != null)
                {
                    ActiveFilterService.ActiveFilterChanged -= RibbonController.Refresh;
                    ActiveFilterService.Shutdown();
                }
                ModifyTabInjector?.Remove();
            }
            catch { }

            ribbonPanel?.Remove();
            return Result.Succeeded;
        }

        private static void OnFirstIdling(object sender, IdlingEventArgs e)
        {
            var uiApp = sender as UIApplication;
            if (uiApp == null) return;

            try { uiApp.Idling -= OnFirstIdling; } catch { }

            CaptureUiApplication(uiApp);

            // Moving the pulldown onto the Modify tab uses the unsupported AdWindows ribbon,
            // so a failure here must be silent: the button simply stays on the RK Tools tab.
            if (Models.AppSettings.PlaceOnModifyTab)
            {
                try
                {
                    ModifyTabInjector?.TryInject(
                        Services.Ribbon.RibbonController.PulldownName, "RK Tools");
                }
                catch (Exception ex)
                {
                    Logger?.Error("Modify tab placement failed", ex);
                }
            }
        }

        /// <summary>Records the current UIApplication and hands it to the filter service.</summary>
        public static void CaptureUiApplication(UIApplication uiApp)
        {
            if (uiApp == null) return;

            UiApplication = uiApp;
            ActiveFilterService?.Initialize(uiApp);
        }

        public static void LogCrash(string source, Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath));
                string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] SOURCE: {source}\n" +
                               $"TYPE: {ex?.GetType().FullName}\n" +
                               $"MESSAGE: {ex?.Message}\n" +
                               $"STACK:\n{ex?.StackTrace}\n" +
                               $"INNER: {ex?.InnerException?.Message}\n" +
                               $"INNER STACK:\n{ex?.InnerException?.StackTrace}\n" +
                               new string('=', 80) + "\n";
                File.AppendAllText(CrashLogPath, entry);
            }
            catch { }
        }
    }
}
