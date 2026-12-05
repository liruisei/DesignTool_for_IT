using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinDesign.Client.Services;
using WinDesign.Client.ViewModels;
using WinDesign.Contracts.Numbering;
using WinDesign.Contracts.Pbs;
using WinDesign.Contracts.Projects;

namespace WinDesign.AdminClient.ViewModels;

/// <summary>编号规定中的一行段配置。</summary>
public partial class NumberingSegmentRow : ObservableObject
{
    public NumberingSegmentRow(
        Guid id,
        string source,
        string separator,
        int length,
        string? fixedText)
    {
        Id = id;
        this.source = source;
        this.separator = separator;
        this.length = length;
        this.fixedText = fixedText;
    }

    public Guid Id { get; }

    public IReadOnlyList<NumberingFieldOption> SourceOptions => NumberingFields.Options;
    public IReadOnlyList<string> SeparatorOptions { get; } = new[] { string.Empty, "-" };

    [ObservableProperty]
    private int position;

    [ObservableProperty]
    private string source = NumberingFields.Manual;

    [ObservableProperty]
    private string separator = string.Empty;

    [ObservableProperty]
    private int length = 4;

    [ObservableProperty]
    private string? fixedText;

    public bool IsFixedText =>
        string.Equals(Source, NumberingFields.FixedText, StringComparison.Ordinal);

    public bool IsUnitCode =>
        string.Equals(Source, NumberingFields.UnitCode, StringComparison.Ordinal);

    /// <summary>装置编号长度由项目数据决定，不可手改。</summary>
    public bool IsLengthEditable => !IsUnitCode;

    partial void OnSourceChanged(string value)
    {
        OnPropertyChanged(nameof(IsFixedText));
        OnPropertyChanged(nameof(IsUnitCode));
        OnPropertyChanged(nameof(IsLengthEditable));
    }
}

/// <summary>
/// 项目级设备位号编号规定：先选择项目，再配置有序段。
/// 段来源、长度、段后分隔符、固定文本都在这里维护；顺序号/后缀的具体值由设计端输入。
/// </summary>
public partial class NumberingRuleViewModel : ViewModelBase
{
    private readonly SessionService _session;
    private bool _suppressRuleLoad;
    private int _unitCodeMaxLength = EquipmentTagFormat.DefaultPrefixLength;

    public ObservableCollection<ProjectDto> Projects { get; } = new();
    public ObservableCollection<NumberingSegmentRow> SegmentRows { get; } = new();

    [ObservableProperty]
    private ProjectDto? selectedProject;

    [ObservableProperty]
    private NumberingSegmentRow? selectedSegmentRow;

    [ObservableProperty]
    private string? statusMessage;

    public string Preview => EquipmentTagFormat.ComposePreview(RowsToDtos());

    public string TypeCodeHint =>
        "按行顺序拼装位号；装置编号/设备类型/专业/区域由设计端自动带出，固定文本为常量，" +
        "手动输入、顺序号、后缀由设计端填写。顺序号按配置位数左补零；最后一段的分隔符忽略。";

    public NumberingRuleViewModel(SessionService session)
    {
        _session = session;
        Title = "编号规定";
        _ = RefreshAsync();
    }

    public override Task RefreshAsync() => RunAsync(async () =>
    {
        var result = await _session.Api.GetProjectsAsync();
        var selectedId = SelectedProject?.Id;
        Projects.Clear();
        foreach (var project in result.Items)
        {
            Projects.Add(project);
        }

        _suppressRuleLoad = true;
        SelectedProject = Projects.FirstOrDefault(x => x.Id == selectedId)
                          ?? Projects.FirstOrDefault();
        _suppressRuleLoad = false;

        if (SelectedProject is not null)
        {
            await LoadRuleAsync(SelectedProject);
        }
        else
        {
            ClearRule();
            ErrorMessage = "请先在管理端创建项目";
        }
    });

    partial void OnSelectedProjectChanged(ProjectDto? value)
    {
        if (_suppressRuleLoad || value is null)
        {
            return;
        }

        _ = RunAsync(() => LoadRuleAsync(value));
    }

    [RelayCommand]
    private void AddSegment()
    {
        if (SegmentRows.Count >= EquipmentTagFormat.MaxSegments)
        {
            ErrorMessage = $"最多配置 {EquipmentTagFormat.MaxSegments} 段";
            return;
        }

        var row = new NumberingSegmentRow(
            Guid.Empty,
            NumberingFields.Manual,
            "-",
            EquipmentTagFormat.DefaultPrefixLength,
            null);
        Attach(row);
        SegmentRows.Add(row);
        UpdatePositions();
        SelectedSegmentRow = row;
        OnPropertyChanged(nameof(Preview));
    }

    [RelayCommand]
    private void RemoveSegment()
    {
        if (SelectedSegmentRow is not { } row)
        {
            return;
        }

        var index = SegmentRows.IndexOf(row);
        Detach(row);
        SegmentRows.Remove(row);
        UpdatePositions();
        SelectedSegmentRow = SegmentRows.Count == 0
            ? null
            : SegmentRows[Math.Min(index, SegmentRows.Count - 1)];
        OnPropertyChanged(nameof(Preview));
    }

    [RelayCommand]
    private void MoveSegmentUp()
    {
        if (SelectedSegmentRow is not { } row)
        {
            return;
        }

        var index = SegmentRows.IndexOf(row);
        if (index <= 0)
        {
            return;
        }

        SegmentRows.Move(index, index - 1);
        UpdatePositions();
        SelectedSegmentRow = row;
        OnPropertyChanged(nameof(Preview));
    }

    [RelayCommand]
    private void MoveSegmentDown()
    {
        if (SelectedSegmentRow is not { } row)
        {
            return;
        }

        var index = SegmentRows.IndexOf(row);
        if (index < 0 || index >= SegmentRows.Count - 1)
        {
            return;
        }

        SegmentRows.Move(index, index + 1);
        UpdatePositions();
        SelectedSegmentRow = row;
        OnPropertyChanged(nameof(Preview));
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        var project = SelectedProject
            ?? throw new ApiException("请先选择项目");

        var segments = RowsToDtos();
        var error = EquipmentTagFormat.ValidateRule(segments);
        if (error is not null)
        {
            throw new ApiException(error);
        }

        var request = new UpsertNumberingRuleRequest(
            segments.Select(segment => new UpsertNumberingSegmentRequest(
                segment.Id == Guid.Empty ? null : segment.Id,
                segment.SortOrder,
                segment.Source,
                segment.Separator,
                segment.Length,
                segment.FixedText)).ToList());

        var saved = await _session.Api.SaveNumberingRuleAsync(project.Id, request);
        ApplyRule(saved);
        StatusMessage = $"已保存项目「{project.Code}」的编号规定";
    });

    private async Task LoadRuleAsync(ProjectDto project)
    {
        _unitCodeMaxLength = await LoadUnitCodeMaxLengthAsync(project);
        var rule = await _session.Api.GetNumberingRuleAsync(project.Id);
        ApplyRule(rule);
        StatusMessage = null;
        ErrorMessage = null;
    }

    private void ApplyRule(NumberingRuleDto rule)
    {
        foreach (var row in SegmentRows)
        {
            Detach(row);
        }
        SegmentRows.Clear();

        var segments = rule.Segments.Count == 0
            ? EquipmentTagFormat.CreateDefaultSegments()
            : rule.Segments.OrderBy(x => x.SortOrder).ToList();

        foreach (var segment in segments)
        {
            var row = new NumberingSegmentRow(
                segment.Id,
                segment.Source,
                segment.Separator,
                segment.Length,
                segment.FixedText);
            if (row.IsUnitCode)
            {
                row.Length = _unitCodeMaxLength;
            }

            Attach(row);
            SegmentRows.Add(row);
        }

        UpdatePositions();
        SelectedSegmentRow = SegmentRows.FirstOrDefault();
        OnPropertyChanged(nameof(Preview));
    }

    private List<NumberingSegmentDto> RowsToDtos()
    {
        var rows = SegmentRows.ToList();
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].IsUnitCode)
            {
                rows[i].Length = _unitCodeMaxLength;
            }
        }

        return rows
            .Select((row, index) => new NumberingSegmentDto(
                row.Id,
                index + 1,
                row.Source,
                row.Separator,
                row.Length,
                row.IsFixedText ? row.FixedText?.Trim() : null))
            .ToList();
    }

    private void Attach(NumberingSegmentRow row) =>
        row.PropertyChanged += OnSegmentRowChanged;

    private void Detach(NumberingSegmentRow row) =>
        row.PropertyChanged -= OnSegmentRowChanged;

    private void OnSegmentRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is NumberingSegmentRow row &&
            e.PropertyName == nameof(NumberingSegmentRow.Source) &&
            row.IsUnitCode)
        {
            row.Length = _unitCodeMaxLength;
        }

        OnPropertyChanged(nameof(Preview));
    }

    private void UpdatePositions()
    {
        for (var i = 0; i < SegmentRows.Count; i++)
        {
            SegmentRows[i].Position = i + 1;
        }
    }

    /// <summary>装置编号字段长度取项目 PBS 范围内装置编号的最大长度。</summary>
    private async Task<int> LoadUnitCodeMaxLengthAsync(ProjectDto project)
    {
        var nodes = await _session.Api.GetPbsNodesAsync(project.PlantId);
        var byId = nodes.ToDictionary(x => x.Id);

        bool InScope(PbsNodeDto node)
        {
            if (project.PbsRootNodeId is not Guid rootId)
            {
                return true;
            }

            var current = node;
            var visited = new HashSet<Guid>();
            while (visited.Add(current.Id))
            {
                if (current.Id == rootId)
                {
                    return true;
                }
                if (current.ParentId is not Guid parentId || !byId.TryGetValue(parentId, out var parent))
                {
                    return false;
                }
                current = parent;
            }
            return false;
        }

        var lengths = nodes
            .Where(x => string.Equals(x.NodeType, "Unit", StringComparison.OrdinalIgnoreCase))
            .Where(InScope)
            .Select(x => x.Code?.Length ?? 0)
            .Where(x => x > 0)
            .ToList();

        return lengths.Count == 0
            ? EquipmentTagFormat.DefaultPrefixLength
            : lengths.Max();
    }

    private void ClearRule()
    {
        foreach (var row in SegmentRows)
        {
            Detach(row);
        }
        SegmentRows.Clear();
        SelectedSegmentRow = null;
        StatusMessage = null;
        OnPropertyChanged(nameof(Preview));
    }
}
