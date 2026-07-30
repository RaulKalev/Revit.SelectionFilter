using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json;
using SelectionFilter.Models;
using SelectionFilter.Services.Filtering;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace SelectionFilter.UI
{
    /// <summary>
    /// Modeless editor for the saved selection filters.
    ///
    /// Edits are applied straight to the in-memory definitions so the list summaries stay
    /// live; <see cref="SaveButton_Click"/> (and closing the window) writes them to disk and
    /// refreshes the ribbon dropdown.
    /// </summary>
    public partial class SelectionFilterWindow : Window
    {
        #region Constants

        private const string ConfigFilePath  = @"C:\ProgramData\RK Tools\SelectionFilter\config.json";
        private const string WindowLeftKey   = "SelectionFilterWindow.Left";
        private const string WindowTopKey    = "SelectionFilterWindow.Top";
        private const string WindowWidthKey  = "SelectionFilterWindow.Width";
        private const string WindowHeightKey = "SelectionFilterWindow.Height";
        private const string OnlyUsedCategoriesKey = "SelectionFilterWindow.OnlyUsedCategories";

        /// <summary>Element types scanned per category when collecting parameter names.</summary>
        private const int ParameterSampleLimit = 40;

        #endregion

        #region Fields

        private readonly WindowResizer _windowResizer;
        private readonly UIApplication _uiApplication;
        private readonly Services.Revit.RevitExternalEventService _externalEventService;

        private bool _isDarkMode = true;
        private bool _isLoaded;

        /// <summary>Set while a filter is being loaded into the editor, to ignore control events.</summary>
        private bool _isPopulating;

        private readonly ObservableCollection<FilterListItem> _filters = new ObservableCollection<FilterListItem>();
        private readonly List<CheckItem> _allCategories = new List<CheckItem>();
        private readonly List<CheckItem> _allFamilies = new List<CheckItem>();
        private readonly List<CheckItem> _allTypes = new List<CheckItem>();

        private HashSet<long> _categoriesUsedInModel;
        private bool _familiesLoadedForCurrentFilter;
        private bool _parametersLoadedForCurrentFilter;

        #endregion

        public SelectionFilterWindow(UIApplication app, Services.Revit.RevitExternalEventService externalEventService)
        {
            _uiApplication = app;
            _externalEventService = externalEventService;

            InitializeComponent();

            DataContext = this;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Opacity = 0;

            _windowResizer = new WindowResizer(this);
            Closed += Window_Closed;
            MouseLeftButtonUp += Window_MouseLeftButtonUp;

            LoadThemeState();
            LoadWindowState();

            BuildCategoryList();
            LoadFilters();

            FilterListBox.ItemsSource = _filters;
            CategoryListBox.ItemsSource = CollectionViewSource.GetDefaultView(_allCategories);
            FamilyListBox.ItemsSource = CollectionViewSource.GetDefaultView(_allFamilies);
            TypeListBox.ItemsSource = CollectionViewSource.GetDefaultView(_allTypes);

            ApplyCategoryFilterView();

            if (_filters.Count > 0) FilterListBox.SelectedIndex = 0;
            else ShowEmptyState(true);

            _isLoaded = true;
            UpdateStatus();
            Opacity = 1;
        }

        #region Bound collections

        /// <summary>Operator choices for the rule rows; bound from the rule DataTemplate.</summary>
        public IReadOnlyList<OperatorOption> OperatorOptions => OperatorOption.All;

        /// <summary>Parameter name suggestions gathered from the model for the current categories.</summary>
        public ObservableCollection<string> AvailableParameterNames { get; } = new ObservableCollection<string>();

        #endregion

        #region Current selection

        private FilterListItem SelectedItem => FilterListBox?.SelectedItem as FilterListItem;

        private SelectionFilterDefinition SelectedFilter => SelectedItem?.Definition;

        #endregion

        #region Filter list

        private void LoadFilters()
        {
            _filters.Clear();
            foreach (var definition in FilterStore.Reload())
                _filters.Add(new FilterListItem(definition));
        }

        private void FilterListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            PopulateEditor();
        }

        private void AddFilterButton_Click(object sender, RoutedEventArgs e)
        {
            var definition = new SelectionFilterDefinition
            {
                Name = MakeUniqueName("New Filter")
            };

            var item = new FilterListItem(definition);
            _filters.Add(item);
            FilterListBox.SelectedItem = item;
            FilterListBox.ScrollIntoView(item);

            FilterNameBox.Focus();
            FilterNameBox.SelectAll();
            UpdateStatus();
        }

        private void DuplicateFilterButton_Click(object sender, RoutedEventArgs e)
        {
            var source = SelectedFilter;
            if (source == null) return;

            var copy = source.Clone();
            copy.Name = MakeUniqueName($"{source.Name} copy");

            var item = new FilterListItem(copy);
            _filters.Insert(_filters.IndexOf(SelectedItem) + 1, item);
            FilterListBox.SelectedItem = item;
            UpdateStatus();
        }

        private void DeleteFilterButton_Click(object sender, RoutedEventArgs e)
        {
            var item = SelectedItem;
            if (item == null) return;

            var confirm = MessageBox.Show(
                $"Delete the filter \"{item.Name}\"?",
                "Selection Filter",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            // Deleting the filter that is currently enforcing selection must also stop it.
            if (App.ActiveFilterService?.ActiveFilter?.Id == item.Definition.Id)
                App.ActiveFilterService.Deactivate();

            int index = _filters.IndexOf(item);
            _filters.Remove(item);

            if (_filters.Count > 0)
                FilterListBox.SelectedIndex = Math.Min(index, _filters.Count - 1);
            else
                PopulateEditor();

            UpdateStatus();
        }

        private void MoveUpButton_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

        private void MoveDownButton_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

        private void MoveSelected(int offset)
        {
            var item = SelectedItem;
            if (item == null) return;

            int index = _filters.IndexOf(item);
            int target = index + offset;
            if (target < 0 || target >= _filters.Count) return;

            _filters.Move(index, target);
            FilterListBox.SelectedItem = item;
            FilterListBox.ScrollIntoView(item);
            UpdateStatus();
        }

        private void ActivateButton_Click(object sender, RoutedEventArgs e)
        {
            var filter = SelectedFilter;
            if (filter == null) return;

            // Activation resolves the filter through the store, so persist first.
            SaveFilters();
            App.ActiveFilterService?.Activate(FilterStore.GetById(filter.Id) ?? filter);

            // Anything already selected in the model should obey the filter straight away.
            if (App.ActiveFilterService?.IsActive == true)
            {
                _externalEventService?.Raise(new Services.Revit.TrimSelectionRequest(removed =>
                {
                    if (removed > 0)
                        StatusText.Text = $"Removed {removed} element{(removed == 1 ? "" : "s")} " +
                                          "from the current selection.";
                }));
            }

            UpdateStatus();
        }

        private string MakeUniqueName(string baseName)
        {
            var existing = new HashSet<string>(_filters.Select(f => f.Name), StringComparer.CurrentCultureIgnoreCase);
            if (!existing.Contains(baseName)) return baseName;

            for (int i = 2; i < 1000; i++)
            {
                string candidate = $"{baseName} {i}";
                if (!existing.Contains(candidate)) return candidate;
            }
            return baseName;
        }

        #endregion

        #region Editor population

        private void PopulateEditor()
        {
            var filter = SelectedFilter;

            ShowEmptyState(filter == null);
            if (filter == null) return;

            _isPopulating = true;
            try
            {
                FilterNameBox.Text = filter.Name;
                ShowInRibbonCheck.IsChecked = filter.ShowInRibbon;

                var selectedCategories = new HashSet<string>(filter.Categories ?? new List<string>(),
                                                             StringComparer.OrdinalIgnoreCase);
                foreach (var item in _allCategories)
                    item.SetCheckedSilently(selectedCategories.Contains(item.Key));

                MatchAllRadio.IsChecked = filter.MatchAllRules;
                MatchAnyRadio.IsChecked = !filter.MatchAllRules;
                RulesItemsControl.ItemsSource = filter.Rules;

                // Families, types and parameter names are pulled from the model lazily,
                // because scanning is far slower than showing the category list.
                _allFamilies.Clear();
                _allTypes.Clear();
                CollectionViewSource.GetDefaultView(_allFamilies).Refresh();
                CollectionViewSource.GetDefaultView(_allTypes).Refresh();
                _familiesLoadedForCurrentFilter = false;
                _parametersLoadedForCurrentFilter = false;
            }
            finally
            {
                _isPopulating = false;
            }

            UpdateCategoryCountText();
            LoadTabDataIfNeeded();
        }

        private void ShowEmptyState(bool isEmpty)
        {
            EmptyStatePanel.Visibility = isEmpty ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            EditorPanel.Visibility = isEmpty ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        }

        private void EditorTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, EditorTabs)) return;
            LoadTabDataIfNeeded();
        }

        private void LoadTabDataIfNeeded()
        {
            if (!_isLoaded || SelectedFilter == null) return;

            switch (EditorTabs.SelectedIndex)
            {
                case 1 when !_familiesLoadedForCurrentFilter:
                    LoadFamiliesAndTypes();
                    break;
                case 2 when !_parametersLoadedForCurrentFilter:
                    LoadParameterNames();
                    break;
            }
        }

        #endregion

        #region Name / ribbon visibility

        private void FilterNameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isPopulating || SelectedItem == null) return;

            SelectedItem.Name = FilterNameBox.Text;
            UpdateStatus();
        }

        private void ShowInRibbonCheck_Click(object sender, RoutedEventArgs e)
        {
            if (_isPopulating || SelectedItem == null) return;

            SelectedItem.ShowInRibbon = ShowInRibbonCheck.IsChecked == true;
            UpdateStatus();
        }

        #endregion

        #region Categories

        private void BuildCategoryList()
        {
            _allCategories.Clear();

            var doc = _uiApplication?.ActiveUIDocument?.Document;
            if (doc == null) return;

            foreach (var entry in CategoryUtils.GetSelectableCategories(doc))
            {
                var item = new CheckItem(entry.BuiltInName, entry.DisplayName,
                                         entry.IsAnnotation ? "Annotation" : "Model");
                item.CheckedChanged += OnCategoryToggled;
                _allCategories.Add(item);
            }
        }

        private void OnCategoryToggled(CheckItem item)
        {
            if (_isPopulating) return;

            var filter = SelectedFilter;
            if (filter == null) return;

            if (item.IsChecked)
            {
                if (!filter.Categories.Contains(item.Key)) filter.Categories.Add(item.Key);
            }
            else
            {
                filter.Categories.Remove(item.Key);
            }

            // The family / type / parameter lists are scoped by category, so they are now stale.
            _familiesLoadedForCurrentFilter = false;
            _parametersLoadedForCurrentFilter = false;

            UpdateCategoryCountText();
            UpdateStatus();
        }

        private void CategorySearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyCategoryFilterView();

        private void OnlyUsedCategoriesCheck_Click(object sender, RoutedEventArgs e)
        {
            if (OnlyUsedCategoriesCheck.IsChecked == true && _categoriesUsedInModel == null)
            {
                Mouse.OverrideCursor = Cursors.Wait;
                try
                {
                    _categoriesUsedInModel =
                        CategoryUtils.GetCategoriesUsedInModel(_uiApplication?.ActiveUIDocument?.Document);
                }
                finally
                {
                    Mouse.OverrideCursor = null;
                }
            }

            ApplyCategoryFilterView();
            SaveWindowState();
        }

        private void ApplyCategoryFilterView()
        {
            var view = CollectionViewSource.GetDefaultView(_allCategories);
            if (view == null) return;

            string search = CategorySearchBox?.Text?.Trim() ?? string.Empty;
            bool onlyUsed = OnlyUsedCategoriesCheck?.IsChecked == true && _categoriesUsedInModel != null;

            view.Filter = obj =>
            {
                if (!(obj is CheckItem item)) return false;

                // Checked categories always stay visible so a filtered view never hides a choice.
                if (item.IsChecked) return true;

                if (search.Length > 0 &&
                    item.Display.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) < 0)
                    return false;

                if (onlyUsed &&
                    CategoryUtils.TryGetIdValue(item.Key, out long idValue) &&
                    !_categoriesUsedInModel.Contains(idValue))
                    return false;

                return true;
            };

            view.Refresh();
        }

        private void CheckAllCategories_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in CollectionViewSource.GetDefaultView(_allCategories).Cast<CheckItem>().ToList())
                item.IsChecked = true;
        }

        private void UncheckAllCategories_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _allCategories)
                item.IsChecked = false;
        }

        private void UpdateCategoryCountText()
        {
            int count = SelectedFilter?.Categories?.Count ?? 0;
            CategoryCountText.Text = count == 0
                ? "No categories selected — the filter matches every category."
                : $"{count} categor{(count == 1 ? "y" : "ies")} selected.";
        }

        #endregion

        #region Families and types

        private void ReloadFamiliesTypes_Click(object sender, RoutedEventArgs e)
        {
            _familiesLoadedForCurrentFilter = false;
            LoadFamiliesAndTypes();
        }

        /// <summary>
        /// Collects the family and type names available in the model, restricted to the
        /// filter's chosen categories. Element types are used rather than instances so that
        /// types not yet placed are still offered.
        /// </summary>
        private void LoadFamiliesAndTypes()
        {
            var filter = SelectedFilter;
            var doc = _uiApplication?.ActiveUIDocument?.Document;
            if (filter == null || doc == null) return;

            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                var categoryIds = CategoryUtils.ToIdValueSet(filter.Categories);

                var families = new SortedDictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
                var types = new SortedDictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);

                foreach (var element in new FilteredElementCollector(doc).WhereElementIsElementType())
                {
                    if (!(element is ElementType elementType)) continue;

                    var cat = elementType.Category;
                    if (cat?.Id == null) continue;

                    if (categoryIds.Count > 0 && !categoryIds.Contains(CategoryUtils.IdValue(cat.Id)))
                        continue;

                    string familyName = elementType.FamilyName;
                    string typeName = elementType.Name;

                    if (!string.IsNullOrWhiteSpace(familyName) && !families.ContainsKey(familyName))
                        families[familyName] = cat.Name;

                    if (!string.IsNullOrWhiteSpace(typeName) && !types.ContainsKey(typeName))
                        types[typeName] = string.IsNullOrWhiteSpace(familyName) ? cat.Name : familyName;
                }

                var selectedFamilies = new HashSet<string>(filter.Families ?? new List<string>(),
                                                           StringComparer.CurrentCultureIgnoreCase);
                var selectedTypes = new HashSet<string>(filter.Types ?? new List<string>(),
                                                        StringComparer.CurrentCultureIgnoreCase);

                // Keep saved entries that are absent from this model so opening a filter in a
                // different project does not silently discard its criteria.
                foreach (var saved in selectedFamilies.Where(f => !families.ContainsKey(f)).ToList())
                    families[saved] = "not in this model";
                foreach (var saved in selectedTypes.Where(t => !types.ContainsKey(t)).ToList())
                    types[saved] = "not in this model";

                RebuildCheckList(_allFamilies, families, selectedFamilies, OnFamilyToggled);
                RebuildCheckList(_allTypes, types, selectedTypes, OnTypeToggled);

                ApplyFamilyFilterView();
                ApplyTypeFilterView();

                _familiesLoadedForCurrentFilter = true;
                FamilyTypeHintText.Text = families.Count == 0 && types.Count == 0
                    ? "Nothing found. Select categories first, or check that the model contains matching types."
                    : "Leave both lists empty to match every family and type in the selected categories.";
            }
            catch (Exception ex)
            {
                App.Logger?.Error("Failed to load families and types", ex);
                FamilyTypeHintText.Text = "Families and types could not be read from the model.";
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private void RebuildCheckList(List<CheckItem> target,
                                      SortedDictionary<string, string> source,
                                      HashSet<string> selected,
                                      Action<CheckItem> onToggled)
        {
            target.Clear();

            foreach (var pair in source)
            {
                var item = new CheckItem(pair.Key, pair.Key, pair.Value);
                item.SetCheckedSilently(selected.Contains(pair.Key));
                item.CheckedChanged += onToggled;
                target.Add(item);
            }

            CollectionViewSource.GetDefaultView(target).Refresh();
        }

        private void OnFamilyToggled(CheckItem item) => ToggleInList(item, SelectedFilter?.Families);

        private void OnTypeToggled(CheckItem item) => ToggleInList(item, SelectedFilter?.Types);

        private void ToggleInList(CheckItem item, List<string> target)
        {
            if (_isPopulating || target == null) return;

            if (item.IsChecked)
            {
                if (!target.Contains(item.Key)) target.Add(item.Key);
            }
            else
            {
                target.Remove(item.Key);
            }

            UpdateStatus();
        }

        private void FamilySearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFamilyFilterView();

        private void TypeSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyTypeFilterView();

        private void ApplyFamilyFilterView() =>
            ApplyNameFilterView(_allFamilies, FamilySearchBox?.Text);

        private void ApplyTypeFilterView() =>
            ApplyNameFilterView(_allTypes, TypeSearchBox?.Text);

        private static void ApplyNameFilterView(List<CheckItem> items, string searchText)
        {
            var view = CollectionViewSource.GetDefaultView(items);
            if (view == null) return;

            string search = searchText?.Trim() ?? string.Empty;

            view.Filter = obj =>
            {
                if (!(obj is CheckItem item)) return false;
                if (item.IsChecked) return true;
                if (search.Length == 0) return true;
                return item.Display.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0;
            };

            view.Refresh();
        }

        private void ClearFamilies_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _allFamilies) item.IsChecked = false;
        }

        private void ClearTypes_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _allTypes) item.IsChecked = false;
        }

        #endregion

        #region Parameter rules

        private void MatchMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_isPopulating || SelectedFilter == null) return;

            SelectedFilter.MatchAllRules = MatchAllRadio.IsChecked == true;
            UpdateStatus();
        }

        private void AddRuleButton_Click(object sender, RoutedEventArgs e)
        {
            var filter = SelectedFilter;
            if (filter == null) return;

            filter.Rules.Add(new ParameterRule());
            UpdateStatus();
        }

        private void RemoveRuleButton_Click(object sender, RoutedEventArgs e)
        {
            var filter = SelectedFilter;
            if (filter == null) return;

            if ((sender as Button)?.Tag is ParameterRule rule)
            {
                filter.Rules.Remove(rule);
                UpdateStatus();
            }
        }

        /// <summary>
        /// Builds the parameter-name suggestion list by sampling element types and instances
        /// in the filter's categories. Sampling is capped so a large model stays responsive.
        /// </summary>
        private void LoadParameterNames()
        {
            var filter = SelectedFilter;
            var doc = _uiApplication?.ActiveUIDocument?.Document;
            if (filter == null || doc == null) return;

            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
                var categoryIds = CategoryUtils.ToIdValueSet(filter.Categories);

                var collector = new FilteredElementCollector(doc).WhereElementIsNotElementType();
                int sampled = 0;

                foreach (var element in collector)
                {
                    if (element?.Category?.Id == null) continue;

                    if (categoryIds.Count > 0 &&
                        !categoryIds.Contains(CategoryUtils.IdValue(element.Category.Id)))
                        continue;

                    CollectParameterNames(element, names);

                    var typeId = element.GetTypeId();
                    if (typeId != null && typeId != ElementId.InvalidElementId)
                        CollectParameterNames(doc.GetElement(typeId), names);

                    if (++sampled >= ParameterSampleLimit * Math.Max(1, categoryIds.Count)) break;
                }

                AvailableParameterNames.Clear();
                foreach (var name in names) AvailableParameterNames.Add(name);

                _parametersLoadedForCurrentFilter = true;
            }
            catch (Exception ex)
            {
                App.Logger?.Error("Failed to collect parameter names", ex);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private static void CollectParameterNames(Element element, SortedSet<string> names)
        {
            if (element == null) return;

            foreach (Parameter parameter in element.Parameters)
            {
                var name = parameter?.Definition?.Name;
                if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
            }
        }

        #endregion

        #region Save

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            SaveFilters();
            StatusText.Text = $"Saved {_filters.Count} filter{(_filters.Count == 1 ? "" : "s")} to {FilterStore.FilePath}";
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

        private void SaveFilters()
        {
            try
            {
                foreach (var item in _filters)
                {
                    if (string.IsNullOrWhiteSpace(item.Definition.Name))
                        item.Name = MakeUniqueName("Unnamed Filter");
                }

                FilterStore.Save(_filters.Select(f => f.Definition));

                // The active filter's matcher caches its criteria, so it has to be rebuilt
                // whenever the filter is saved — even when the definition object is the same
                // instance that was activated.
                var active = App.ActiveFilterService?.ActiveFilter;
                if (active != null)
                {
                    var updated = FilterStore.GetById(active.Id);
                    if (updated == null) App.ActiveFilterService.Deactivate();
                    else App.ActiveFilterService.SetActive(updated);
                }

                foreach (var item in _filters) item.Refresh();
            }
            catch (Exception ex)
            {
                App.Logger?.Error("Failed to save filters", ex);
                MessageBox.Show($"The filters could not be saved.\n\n{ex.Message}",
                                "Selection Filter", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void UpdateStatus()
        {
            if (!_isLoaded) return;

            SelectedItem?.Refresh();

            int ribbonCount = _filters.Count(f => f.ShowInRibbon);
            var active = App.ActiveFilterService?.ActiveFilter;

            string text = $"{_filters.Count} filter{(_filters.Count == 1 ? "" : "s")}, " +
                          $"{ribbonCount} in the ribbon dropdown";

            if (ribbonCount > FilterStore.MaxRibbonSlots)
                text += $" (only the first {FilterStore.MaxRibbonSlots} fit)";

            if (active != null) text += $"  ·  active: {active.Name}";

            StatusText.Text = text;
        }

        #endregion

        #region Window chrome / resize handlers

        private void Window_Closed(object sender, EventArgs e)
        {
            SaveFilters();
            SaveWindowState();
        }

        private void LeftEdge_MouseEnter(object sender, MouseEventArgs e)          => Cursor = Cursors.SizeWE;
        private void RightEdge_MouseEnter(object sender, MouseEventArgs e)         => Cursor = Cursors.SizeWE;
        private void BottomEdge_MouseEnter(object sender, MouseEventArgs e)        => Cursor = Cursors.SizeNS;
        private void Edge_MouseLeave(object sender, MouseEventArgs e)              => Cursor = Cursors.Arrow;
        private void BottomLeftCorner_MouseEnter(object sender, MouseEventArgs e)  => Cursor = Cursors.SizeNESW;
        private void BottomRightCorner_MouseEnter(object sender, MouseEventArgs e) => Cursor = Cursors.SizeNWSE;

        private void Window_MouseMove(object sender, MouseEventArgs e)                            => _windowResizer.ResizeWindow(e);
        private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)              => _windowResizer.StopResizing();
        private void LeftEdge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)          => _windowResizer.StartResizing(e, ResizeDirection.Left);
        private void RightEdge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)         => _windowResizer.StartResizing(e, ResizeDirection.Right);
        private void BottomEdge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)        => _windowResizer.StartResizing(e, ResizeDirection.Bottom);
        private void BottomLeftCorner_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)  => _windowResizer.StartResizing(e, ResizeDirection.BottomLeft);
        private void BottomRightCorner_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => _windowResizer.StartResizing(e, ResizeDirection.BottomRight);

        #endregion

        #region Theme

        private ResourceDictionary _currentThemeDictionary;

        private void LoadTheme()
        {
            try
            {
                var themeUri = new Uri(_isDarkMode
                    ? "pack://application:,,,/SelectionFilter;component/UI/Themes/DarkTheme.xaml"
                    : "pack://application:,,,/SelectionFilter;component/UI/Themes/LightTheme.xaml",
                    UriKind.Absolute);

                var newDict = new ResourceDictionary { Source = themeUri };

                if (_currentThemeDictionary != null)
                    Resources.MergedDictionaries.Remove(_currentThemeDictionary);

                Resources.MergedDictionaries.Add(newDict);
                _currentThemeDictionary = newDict;
            }
            catch (Exception ex)
            {
                App.Logger?.Error("Error loading theme", ex);
            }
        }

        private void ToggleTheme_Click(object sender, RoutedEventArgs e)
        {
            _isDarkMode = ThemeToggleButton.IsChecked == true;
            LoadTheme();
            SaveThemeState();
            UpdateThemeToggleIcon();
        }

        private void UpdateThemeToggleIcon()
        {
            var icon = ThemeToggleButton?.Template?.FindName("ThemeToggleIcon", ThemeToggleButton)
                       as MaterialDesignThemes.Wpf.PackIcon;
            if (icon != null)
            {
                icon.Kind = _isDarkMode
                    ? MaterialDesignThemes.Wpf.PackIconKind.ToggleSwitchOffOutline
                    : MaterialDesignThemes.Wpf.PackIconKind.ToggleSwitchOutline;
            }
        }

        private void LoadThemeState()
        {
            try
            {
                var config = LoadConfig();
                if (TryGetBool(config, "IsDarkMode", out bool isDark))
                    _isDarkMode = isDark;
            }
            catch { }

            if (ThemeToggleButton != null)
            {
                ThemeToggleButton.IsChecked = _isDarkMode;
                UpdateThemeToggleIcon();
            }

            LoadTheme();
        }

        private void SaveThemeState()
        {
            try
            {
                var config = LoadConfig();
                config["IsDarkMode"] = _isDarkMode;
                SaveConfig(config);
            }
            catch { }
        }

        #endregion

        #region Window State

        private void LoadWindowState()
        {
            try
            {
                var config    = LoadConfig();
                bool hasLeft   = TryGetDouble(config, WindowLeftKey,   out double left);
                bool hasTop    = TryGetDouble(config, WindowTopKey,    out double top);
                bool hasWidth  = TryGetDouble(config, WindowWidthKey,  out double width);
                bool hasHeight = TryGetDouble(config, WindowHeightKey, out double height);

                if (TryGetBool(config, OnlyUsedCategoriesKey, out bool onlyUsed) && onlyUsed)
                {
                    OnlyUsedCategoriesCheck.IsChecked = true;
                    _categoriesUsedInModel =
                        CategoryUtils.GetCategoriesUsedInModel(_uiApplication?.ActiveUIDocument?.Document);
                }

                bool hasSize = hasWidth && hasHeight && width > 0 && height > 0;
                bool hasPos  = hasLeft  && hasTop   && !double.IsNaN(left) && !double.IsNaN(top);

                if (!hasSize && !hasPos) return;

                WindowStartupLocation = WindowStartupLocation.Manual;

                if (hasSize)
                {
                    Width  = Math.Max(MinWidth,  width);
                    Height = Math.Max(MinHeight, height);
                }

                if (hasPos)
                {
                    Left = left;
                    Top  = top;
                }
            }
            catch { }
        }

        private void SaveWindowState()
        {
            try
            {
                var config = LoadConfig();
                var bounds = WindowState == WindowState.Normal
                    ? new Rect(Left, Top, Width, Height)
                    : RestoreBounds;

                config[WindowLeftKey]   = bounds.Left;
                config[WindowTopKey]    = bounds.Top;
                config[WindowWidthKey]  = bounds.Width;
                config[WindowHeightKey] = bounds.Height;
                config[OnlyUsedCategoriesKey] = OnlyUsedCategoriesCheck?.IsChecked == true;

                SaveConfig(config);
            }
            catch { }
        }

        #endregion

        #region Config Helpers

        private Dictionary<string, object> LoadConfig()
        {
            try
            {
                if (File.Exists(ConfigFilePath))
                {
                    var json   = File.ReadAllText(ConfigFilePath);
                    var config = JsonConvert.DeserializeObject<Dictionary<string, object>>(json);
                    if (config != null) return config;
                }
            }
            catch { }

            return new Dictionary<string, object>();
        }

        private void SaveConfig(Dictionary<string, object> config)
        {
            var dir = Path.GetDirectoryName(ConfigFilePath);
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(ConfigFilePath, JsonConvert.SerializeObject(config, Formatting.Indented));
        }

        private static bool TryGetBool(Dictionary<string, object> config, string key, out bool value)
        {
            value = false;
            if (!config.TryGetValue(key, out var raw) || raw == null) return false;

            if (raw is bool boolVal)                                   { value = boolVal; return true; }
            if (raw is Newtonsoft.Json.Linq.JToken t && t.Type == Newtonsoft.Json.Linq.JTokenType.Boolean)
                                                                       { value = (bool)t; return true; }
            if (raw is string s && bool.TryParse(s, out var parsed))   { value = parsed; return true; }

            return false;
        }

        private static bool TryGetDouble(Dictionary<string, object> config, string key, out double value)
        {
            value = 0;
            if (!config.TryGetValue(key, out var raw) || raw == null) return false;

            switch (raw)
            {
                case double d:   value = d;         return true;
                case float  f:   value = f;         return true;
                case decimal m:  value = (double)m; return true;
                case long   l:   value = l;         return true;
                case int    i:   value = i;         return true;
                case Newtonsoft.Json.Linq.JToken t when t.Type == Newtonsoft.Json.Linq.JTokenType.Float
                    || t.Type == Newtonsoft.Json.Linq.JTokenType.Integer:
                    value = (double)t; return true;
                case string s when double.TryParse(s, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var p):
                    value = p; return true;
            }

            return false;
        }

        #endregion
    }
}
