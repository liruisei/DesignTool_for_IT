using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinDesign.Client.Services;
using WinDesign.Client.ViewModels;
using WinDesign.DesignClient.ViewModels;
using WinDesign.Contracts.Equipment;

namespace WinDesign.DesignClient.Views;

public partial class EquipmentIndexView : UserControl
{
    /// <summary>
    /// 嵌入模式：去掉页面外边距与卡片边框/底色，用于嵌在其他模块内（如信息设计下方）。
    /// 独立标签页保持默认值 false。
    /// </summary>
    public static readonly DependencyProperty IsEmbeddedProperty =
        DependencyProperty.Register(
            nameof(IsEmbedded), typeof(bool), typeof(EquipmentIndexView),
            new PropertyMetadata(false));

    private readonly Dictionary<DataGridColumn, string> _columnFilters = new();
    private readonly Dictionary<DataGridColumn, PropertyInfo?> _columnProperties = new();
    private readonly HashSet<ComboBox> _hookedFilterBoxes = new();
    /// <summary>索引表全部数据列，按冻结数量在两个 DataGrid 之间移动。</summary>
    private readonly List<DataGridColumn> _dataColumns = new();
    private ICollectionView? _equipmentView;
    private ObservableCollection<EquipmentDto>? _equipmentSource;
    private CheckBox? _selectAllCheckBox;
    private ScrollViewer? _frozenScroll;
    private ScrollViewer? _equipmentScroll;
    private bool _syncingScroll;
    private bool _syncingSelection;
    private DataGridColumn? _checkBoxColumn;
    private bool _applyingFrozenColumns;

    public EquipmentIndexView()
    {
        InitializeComponent();

        // 恢复当前账号的冻结列数与列顺序；再按冻结数量把列分配到冻结区和滚动区。
        FrozenColumnCountBox.SelectedIndex = Math.Clamp(
            ViewPreferencesService.IndexTableFrozenColumns, 0, FrozenColumnCountBox.Items.Count - 1);

        _checkBoxColumn = FrozenEquipmentGrid.Columns.Count > 0
            ? FrozenEquipmentGrid.Columns[0]
            : null;
        _dataColumns.AddRange(EquipmentGrid.Columns);
        ApplySavedColumnOrder(_dataColumns, ViewPreferencesService.IndexTableColumnOrder);
        EquipmentGrid.Columns.Clear();
        ApplyFrozenColumnCount(FrozenColumnCountBox.SelectedIndex);

        DataContextChanged += OnDataContextChanged;
    }

    public bool IsEmbedded
    {
        get => (bool)GetValue(IsEmbeddedProperty);
        set => SetValue(IsEmbeddedProperty, value);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_equipmentView is not null)
        {
            _equipmentView.CollectionChanged -= OnEquipmentViewChanged;
        }

        if (e.NewValue is not EquipmentIndexViewModel viewModel)
        {
            _equipmentView = null;
            _equipmentSource = null;
            return;
        }

        _equipmentSource = viewModel.Equipments;

        // 逐列筛选挂在 DataGrid 默认的集合视图上：与点击表头排序、服务端过滤共用同一个视图。
        _equipmentView = CollectionViewSource.GetDefaultView(viewModel.Equipments);
        _equipmentView.Filter = MatchesColumnFilters;
        _equipmentView.CollectionChanged += OnEquipmentViewChanged;
        UpdateSelectAllState();
    }

    private void OnEquipmentViewChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => UpdateSelectAllState();

    /// <summary>
    /// 可编辑下拉框的文本变化走 TextBoxBase.TextChanged 路由事件（ComboBox 本身没有 TextChanged）。
    /// 与信息设计页使用同一套筛选交互。
    /// </summary>
    private void OnColumnFilterComboLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox combo)
        {
            return;
        }

        if (_hookedFilterBoxes.Add(combo))
        {
            combo.AddHandler(
                TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler(OnColumnFilterTextChanged),
                handledEventsToo: true);
        }

        RefreshFilterOptions(combo);
    }

    private void OnColumnFilterDropDownOpened(object? sender, EventArgs e)
    {
        if (sender is ComboBox combo)
        {
            RefreshFilterOptions(combo);
        }
    }

    private void OnColumnFilterDropDownClosed(object? sender, EventArgs e)
    {
        if (sender is ComboBox { Tag: DataGridColumn column } combo)
        {
            ApplyColumnFilter(column, combo.Text);
        }
    }

    private void OnColumnFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is ComboBox { Tag: DataGridColumn column } combo)
        {
            ApplyColumnFilter(column, combo.Text);
        }
    }

    private void ApplyColumnFilter(DataGridColumn column, string? text)
    {
        text = text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            _columnFilters.Remove(column);
        }
        else
        {
            _columnFilters[column] = text;
        }

        _equipmentView?.Refresh();
    }

    /// <summary>下拉列出该列全部已有值（不受当前筛选影响），也可继续手工输入。</summary>
    private void RefreshFilterOptions(ComboBox combo)
    {
        if (combo.Tag is not DataGridColumn column
            || GetColumnProperty(column) is not { } property
            || _equipmentSource is null)
        {
            return;
        }

        var values = _equipmentSource
            .Select(row => property.GetValue(row)?.ToString() ?? string.Empty)
            .Where(text => text.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(text => text, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var currentText = combo.Text;
        var options = new List<string> { string.Empty };
        options.AddRange(values);
        combo.ItemsSource = options;
        combo.Text = currentText;
    }

    /// <summary>
    /// 各列筛选为“与”关系：每一列都必须匹配（不区分大小写的包含匹配）才显示该行。
    /// </summary>
    private bool MatchesColumnFilters(object item)
    {
        if (_columnFilters.Count == 0 || item is not EquipmentDto equipment)
        {
            return true;
        }

        foreach (var (column, text) in _columnFilters)
        {
            var value = GetColumnProperty(column)?.GetValue(equipment)?.ToString() ?? string.Empty;
            if (!value.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private PropertyInfo? GetColumnProperty(DataGridColumn column)
    {
        if (_columnProperties.TryGetValue(column, out var cached))
        {
            return cached;
        }

        var path = column.SortMemberPath;
        if (string.IsNullOrWhiteSpace(path)
            && column is DataGridBoundColumn { Binding: Binding binding })
        {
            path = binding.Path?.Path;
        }

        var property = string.IsNullOrWhiteSpace(path)
            ? null
            : typeof(EquipmentDto).GetProperty(path);
        _columnProperties[column] = property;
        return property;
    }

    /// <summary>
    /// 多选完成后，普通单击某一行不应把勾选集合折叠成单选。
    /// 复选框自己的 Preview 处理器负责切换，这里在 DataGrid 处理单元格选择之前拦截；
    /// 表头、滚动条和空白区域仍走默认逻辑（点击空白可清空选择）。
    /// </summary>
    private void OnGridPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid)
        {
            return;
        }

        // 复选框、下拉框和正在编辑的文本框自己处理点击，不能被多选拦截。
        if (FindAncestor<CheckBox>(e.OriginalSource as DependencyObject) is not null ||
            FindAncestor<ComboBox>(e.OriginalSource as DependencyObject) is not null ||
            FindAncestor<TextBox>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        // 只处理数据行；表头、滚动条和空白区域保持 DataGrid 默认行为。
        if (ItemsControl.ContainerFromElement(grid, e.OriginalSource as DependencyObject) is not DataGridRow)
        {
            return;
        }

        // 多选时点击数据单元格允许收起多选并进入编辑；
        // 只有点击行空白处才保持多选，不把勾选集合折叠成单选。
        if (grid.SelectedItems.Count > 1 &&
            FindAncestor<DataGridCell>(e.OriginalSource as DependencyObject) is null)
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// 单击可编辑单元格（名称、安装位置）直接进入编辑。
    /// 放在 MouseUp 之后用 Background 优先级执行，确保上一个单元格已经完成提交。
    /// </summary>
    private void OnGridPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid)
        {
            return;
        }

        if (FindAncestor<CheckBox>(e.OriginalSource as DependencyObject) is not null ||
            FindAncestor<ComboBox>(e.OriginalSource as DependencyObject) is not null ||
            FindAncestor<TextBox>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        if (ItemsControl.ContainerFromElement(grid, e.OriginalSource as DependencyObject) is not DataGridRow row ||
            FindAncestor<DataGridCell>(e.OriginalSource as DependencyObject) is not { } cell)
        {
            return;
        }

        var column = cell.Column;
        if (column is null ||
            column.IsReadOnly ||
            ReferenceEquals(column, _checkBoxColumn) ||
            cell.IsEditing)
        {
            return;
        }


        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (cell.IsEditing || !cell.IsVisible)
            {
                return;
            }

            cell.Focus();
            grid.CurrentCell = new DataGridCellInfo(row.Item, column);
            var started = grid.BeginEdit();
        }));
    }

    /// <summary>
    /// DataGrid 的单元格选中逻辑会吞掉第一次单击，导致复选框点不动。
    /// 在 Preview 阶段直接切换行选中并标记已处理，视觉状态由 IsChecked 绑定回显。
    /// </summary>
    private void OnRowCheckBoxPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is CheckBox && FindAncestorRow(sender as DependencyObject) is { } row)
        {
            row.IsSelected = !row.IsSelected;
            e.Handled = true;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T target)
            {
                return target;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    private static DataGridRow? FindAncestorRow(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is DataGridRow row)
            {
                return row;
            }
            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    private void OnGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
        {
            return;
        }

        _syncingSelection = true;

        // 不能在 SelectionChanged 事务内部清空/添加另一表格的选中项：
        // WPF 选择器可能因重复键抛异常（ComboBox 选择行时会走这里）。
        // 延后到事件处理完成后再同步。
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            try
            {
                SyncSelectedEquipments(EquipmentGrid, FrozenEquipmentGrid);
                if (DataContext is EquipmentIndexViewModel viewModel)
                {
                    // 勾选框绑定 DataGridRow.IsSelected，多选状态统一由 ViewModel 镜像。
                    viewModel.UpdateSelection(EquipmentGrid.SelectedItems.OfType<EquipmentDto>());
                }
                UpdateSelectAllState();
            }
            finally
            {
                _syncingSelection = false;
            }
        }));
    }

    private void OnFrozenGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
        {
            return;
        }

        _syncingSelection = true;

        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            try
            {
                SyncSelectedEquipments(FrozenEquipmentGrid, EquipmentGrid);
                if (DataContext is EquipmentIndexViewModel viewModel)
                {
                    viewModel.UpdateSelection(FrozenEquipmentGrid.SelectedItems.OfType<EquipmentDto>());
                }
                UpdateSelectAllState();
            }
            finally
            {
                _syncingSelection = false;
            }
        }));
    }

    private static void SyncSelectedEquipments(DataGrid source, DataGrid target)
    {
        try
        {
            var selected = source.SelectedItems.Cast<object>().ToList();
            if (target.SelectedItems.Count == selected.Count &&
                selected.All(target.SelectedItems.Contains))
            {
                return;
            }

            // 不要用 SelectedItems.Clear()：两个 DataGrid 共享同一 ItemsSource 时，
            // WPF Selector 会在 ClearItems 内抛重复键异常并直接终止进程。
            // 改为逐项移除/添加，并兜住该 WPF 缺陷。
            foreach (var item in target.SelectedItems.Cast<object>().ToList())
            {
                if (!selected.Contains(item))
                {
                    target.SelectedItems.Remove(item);
                }
            }

            foreach (var item in selected)
            {
                if (!target.SelectedItems.Contains(item))
                {
                    target.SelectedItems.Add(item);
                }
            }
        }
        catch (ArgumentException ex)
        {
            // WPF Selector 内部状态竞争；忽略后本轮视觉同步可能不完整，但不会崩溃。
        }
    }

    // ---------- 冻结列配置 ----------

    private void OnFreezeSettingsClick(object sender, RoutedEventArgs e)
    {
        FreezeSettingsPanel.Visibility = FreezeSettingsPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void OnFrozenColumnCountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_dataColumns.Count == 0)
        {
            return;
        }

        var count = Math.Clamp(FrozenColumnCountBox.SelectedIndex, 0, _dataColumns.Count);
        // 配置即保存，下次启动自动恢复。
        ViewPreferencesService.IndexTableFrozenColumns = count;
        ApplyFrozenColumnCount(count);
    }

    /// <summary>把前 count 个数据列放进冻结区，其余留在可横向滚动的表格中。</summary>
    private void ApplyFrozenColumnCount(int count)
    {
        if (_dataColumns.Count == 0)
        {
            return;
        }

        var clamped = Math.Clamp(count, 0, _dataColumns.Count);

        _applyingFrozenColumns = true;
        try
        {
            // 冻结区第 0 列始终是勾选框，先移除之前移入的数据列。
            while (FrozenEquipmentGrid.Columns.Count > 1)
            {
                FrozenEquipmentGrid.Columns.RemoveAt(1);
            }
            EquipmentGrid.Columns.Clear();

            for (var i = 0; i < _dataColumns.Count; i++)
            {
                if (i < clamped)
                {
                    FrozenEquipmentGrid.Columns.Add(_dataColumns[i]);
                }
                else
                {
                    EquipmentGrid.Columns.Add(_dataColumns[i]);
                }
            }
        }
        finally
        {
            _applyingFrozenColumns = false;
        }

        // 列移动后表头筛选控件会重建，清掉旧筛选值，避免出现“看不见仍在生效”的筛选。
        _columnFilters.Clear();
        _equipmentView?.Refresh();
    }

    // ---------- 列顺序 ----------

    private void OnEquipmentColumnReordered(object? sender, DataGridColumnEventArgs e)
    {
        if (_applyingFrozenColumns)
        {
            return;
        }

        SaveEquipmentColumnOrder();
    }

    private void OnEquipmentColumnReordering(object? sender, DataGridColumnReorderingEventArgs e)
    {
        // 勾选列固定在冻结区第一位，不允许被拖走。
        if (ReferenceEquals(e.Column, _checkBoxColumn))
        {
            e.Cancel = true;
        }
    }

    private void SaveEquipmentColumnOrder()
    {
        var ordered = FrozenEquipmentGrid.Columns.Cast<DataGridColumn>()
            .Where(x => !ReferenceEquals(x, _checkBoxColumn))
            .Concat(EquipmentGrid.Columns.Cast<DataGridColumn>())
            .ToList();

        _dataColumns.Clear();
        _dataColumns.AddRange(ordered);
        ViewPreferencesService.IndexTableColumnOrder = ordered.Select(ColumnKey).ToList();
    }

    private static void ApplySavedColumnOrder(
        List<DataGridColumn> columns,
        IReadOnlyList<string>? savedOrder)
    {
        if (savedOrder is null || savedOrder.Count == 0)
        {
            return;
        }

        var indexes = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < savedOrder.Count; i++)
        {
            indexes[savedOrder[i]] = i;
        }

        var ordered = columns
            .Select((column, index) => (Column: column, Index: index, Key: ColumnKey(column)))
            .OrderBy(x => indexes.TryGetValue(x.Key, out var order) ? order : int.MaxValue)
            .ThenBy(x => x.Index)
            .Select(x => x.Column)
            .ToList();

        columns.Clear();
        columns.AddRange(ordered);
    }

    private static string ColumnKey(DataGridColumn column) =>
        column.Header?.ToString() ?? string.Empty;

    // ---------- 两个表格的纵向滚动同步 ----------

    private void OnEquipmentGridsLoaded(object sender, RoutedEventArgs e)
    {
        if (_frozenScroll is null)
        {
            _frozenScroll = FindVisualChild<ScrollViewer>(FrozenEquipmentGrid);
            if (_frozenScroll is not null)
            {
                _frozenScroll.ScrollChanged += OnFrozenScrollChanged;
            }
        }

        if (_equipmentScroll is null)
        {
            _equipmentScroll = FindVisualChild<ScrollViewer>(EquipmentGrid);
            if (_equipmentScroll is not null)
            {
                _equipmentScroll.ScrollChanged += OnEquipmentScrollChanged;
            }
        }
    }

    private void OnEquipmentScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_syncingScroll || _frozenScroll is null || e.VerticalChange == 0)
        {
            return;
        }

        _syncingScroll = true;
        try
        {
            _frozenScroll.ScrollToVerticalOffset(e.VerticalOffset);
        }
        finally
        {
            _syncingScroll = false;
        }
    }

    private void OnFrozenScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_syncingScroll || _equipmentScroll is null || e.VerticalChange == 0)
        {
            return;
        }

        _syncingScroll = true;
        try
        {
            _equipmentScroll.ScrollToVerticalOffset(e.VerticalOffset);
        }
        finally
        {
            _syncingScroll = false;
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            var descendant = FindVisualChild<T>(child);
            if (descendant is not null)
            {
                return descendant;
            }
        }

        return null;
    }

    private void OnSelectAllCheckBoxLoaded(object sender, RoutedEventArgs e)
    {
        _selectAllCheckBox = sender as CheckBox;
        UpdateSelectAllState();
    }

    /// <summary>
    /// 表头全选框：未全选时一次选中当前列表的全部行，已全选时取消全选。
    /// 拦截 Preview 事件，避免三态复选框自己被切到下一个状态。
    /// </summary>
    private void OnSelectAllCheckBoxPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        var items = EquipmentGrid.Items.Cast<object>().ToList();
        if (items.Count == 0)
        {
            return;
        }

        var selected = new HashSet<object>(EquipmentGrid.SelectedItems.Cast<object>());
        if (items.All(selected.Contains))
        {
            EquipmentGrid.UnselectAll();
        }
        else
        {
            foreach (var item in items)
            {
                if (!selected.Contains(item))
                {
                    EquipmentGrid.SelectedItems.Add(item);
                }
            }
        }

        UpdateSelectAllState();
    }

    /// <summary>根据当前列表（含列筛选后的可见行）回显表头全选框的三态。</summary>
    private void UpdateSelectAllState()
    {
        if (_selectAllCheckBox is null)
        {
            return;
        }

        var total = EquipmentGrid.Items.Count;
        if (total == 0)
        {
            _selectAllCheckBox.IsChecked = false;
            _selectAllCheckBox.IsEnabled = false;
            return;
        }

        var selected = new HashSet<object>(EquipmentGrid.SelectedItems.Cast<object>());
        var selectedCount = EquipmentGrid.Items.Cast<object>().Count(selected.Contains);

        _selectAllCheckBox.IsEnabled = true;
        _selectAllCheckBox.IsChecked = selectedCount == 0
            ? false
            : selectedCount >= total
                ? true
                : null;
    }

    /// <summary>右键行时先把它设为选中行，右键菜单命令才能作用于正确的位号。</summary>
    private void OnGridPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid)
        {
            return;
        }

        if (ItemsControl.ContainerFromElement(grid, e.OriginalSource as DependencyObject) is not DataGridRow row)
        {
            return;
        }

        if (!row.IsSelected)
        {
            grid.SelectedItems.Clear();
            row.IsSelected = true;
        }
    }

    private void OnGridMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid)
        {
            return;
        }

        // 只有双击位号列才打开属性页；其他列单击即可行内编辑。
        if (ItemsControl.ContainerFromElement(grid, e.OriginalSource as DependencyObject) is not DataGridRow)
        {
            return;
        }

        var cell = FindAncestor<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell?.Column is null ||
            !string.Equals(cell.Column.Header?.ToString(), "位号", StringComparison.Ordinal))
        {
            return;
        }

        if (DataContext is EquipmentIndexViewModel viewModel &&
            viewModel.IsSingleSelection &&
            viewModel.EditEquipmentCommand.CanExecute(null))
        {
            viewModel.EditEquipmentCommand.Execute(null);
            e.Handled = true;
        }
    }

    // ---------- 行内编辑：位号列锁定，其余列直接编辑并自动保存 ----------

    /// <summary>
    /// 选中建筑物后写入行并立即保存。下拉框常驻单元格，不依赖 DataGrid 编辑事务；
    /// 即使保存失败，单元格也会立即显示选中的编码。
    /// </summary>
    private void OnBuildingSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        SaveBuildingSelection(sender);
    }

    /// <summary>下拉关闭时再兜底保存一次；选择事件没触发或绑定时序异常时也能落库。</summary>
    private void OnBuildingDropDownClosed(object? sender, EventArgs e)
    {
        SaveBuildingSelection(sender);
    }

    private void SaveBuildingSelection(object? sender)
    {
        if (sender is not ComboBox combo ||
            combo.SelectedItem is not PbsNodeOption option ||
            ResolveRowEquipment(combo) is not { } equipment)
        {
            return;
        }


        // 绑定可能已先把 PbsNodeId 写入行对象，这里再写一次保证生效。
        // 是否需要真正 PUT 由 ViewModel 的快照比较决定：初始绑定时会跳过，用户选择时才会保存。
        typeof(EquipmentDto)
            .GetProperty(nameof(EquipmentDto.PbsNodeId))
            ?.SetValue(equipment, option.Id);


        if (DataContext is EquipmentIndexViewModel viewModel)
        {
            _ = viewModel.SaveRowAsync(equipment);
        }
    }

    /// <summary>编辑模板的 DataContext 正常是行对象；万一被替换，从 DataGridRow 兜底取。</summary>
    private static EquipmentDto? ResolveRowEquipment(ComboBox combo) =>
        combo.DataContext as EquipmentDto ??
        FindAncestor<DataGridRow>(combo)?.Item as EquipmentDto;

    private void OnGridBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        // 位号不允许行内修改，双击位号或点「编辑」走属性页。
        var cancel = e.Column is null ||
                     e.Column.IsReadOnly ||
                     string.Equals(e.Column.Header?.ToString(), "位号", StringComparison.Ordinal);
        if (cancel)
        {
            e.Cancel = true;
        }
    }

    /// <summary>
    /// 单元格提交时把编辑框文本明确写回行，避免绑定在 init-only 属性上静默失败，
    /// 保证后续行提交时的快照比较能识别出修改。
    /// </summary>
    private void OnGridCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {

        if (e.EditAction != DataGridEditAction.Commit ||
            e.Column is null ||
            e.Row.Item is not EquipmentDto equipment ||
            e.EditingElement is not TextBox textBox)
        {
            return;
        }

        switch (e.Column.Header?.ToString())
        {
            case "名称":
                SetProperty(equipment, nameof(EquipmentDto.Name), textBox.Text);
                break;
            case "安装位置":
                SetProperty(
                    equipment,
                    nameof(EquipmentDto.Location),
                    string.IsNullOrWhiteSpace(textBox.Text) ? null : textBox.Text);
                break;
        }
    }

    private static void SetProperty(object target, string propertyName, object? value) =>
        target.GetType().GetProperty(propertyName)?.SetValue(target, value);

    /// <summary>行提交后把名称、所属建筑物、安装位置等写回服务端。</summary>
    private void OnGridRowEditEnding(object? sender, DataGridRowEditEndingEventArgs e)
    {
        var row = e.Row.Item as EquipmentDto;

        if (e.EditAction != DataGridEditAction.Commit ||
            e.Row.Item is not EquipmentDto equipment ||
            equipment.Id == Guid.Empty)
        {
            return;
        }

        if (DataContext is EquipmentIndexViewModel viewModel)
        {
            _ = viewModel.SaveRowAsync(equipment);
        }
    }
}
