using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinDesign.Contracts.Dictionaries;
using WinDesign.Contracts.Equipment;
using WinDesign.Contracts.Numbering;

namespace WinDesign.Client.ViewModels;

public sealed record CodeNameOption(string Code, string Name);

public sealed record EquipmentEditorContext(
    EquipmentDto? Equipment,
    bool IsCopy,
    IReadOnlyList<PbsNodeOption> PbsOptions,
    IReadOnlyList<DictionaryItemDto> EquipmentTypes,
    Guid? DefaultPbsNodeId = null,
    string? DefaultLoopNo = null,
    NumberingRuleDto? NumberingRule = null,
    IReadOnlyDictionary<Guid, string>? UnitCodeByPbsNodeId = null,
    IReadOnlyList<string>? UnitCodeOptions = null,
    string? DefaultUnitCode = null,
    string PbsFieldLabel = "所属建筑物",
    IReadOnlyDictionary<Guid, string>? AreaCodeByPbsNodeId = null,
    Func<string, string, int, CancellationToken, Task<string?>>? NextSequenceAsync = null);

/// <summary>属性页中的一段位号输入。自动来源只读展示，Manual/Suffix/Sequence 可编辑。</summary>
public partial class EquipmentTagSegmentRowViewModel : ObservableObject
{
    private readonly EquipmentEditorViewModel _owner;

    public EquipmentTagSegmentRowViewModel(
        NumberingSegmentDto segment,
        string displaySeparator,
        EquipmentEditorViewModel owner)
    {
        Segment = segment;
        DisplaySeparator = displaySeparator;
        _owner = owner;
    }

    public NumberingSegmentDto Segment { get; }
    public string Source => Segment.Source;
    public string SourceName => NumberingFields.DisplayName(Source);
    public int Length => Segment.Length;
    public string DisplaySeparator { get; }

    public bool IsEditable => NumberingFields.IsVariableSource(Source);
    public bool IsReadOnly => !IsEditable;
    public bool IsSequence => string.Equals(Source, NumberingFields.Sequence, StringComparison.Ordinal);
    public bool IsFixedText => string.Equals(Source, NumberingFields.FixedText, StringComparison.Ordinal);

    /// <summary>用户输入值（Manual / Sequence / Suffix）。</summary>
    [ObservableProperty]
    private string value = string.Empty;

    /// <summary>自动来源/固定文本的只读展示值。</summary>
    [ObservableProperty]
    private string displayValue = string.Empty;

    partial void OnValueChanged(string value) => _owner.OnSegmentValueChanged(this);
}

/// <summary>
/// 设备属性页：基本信息 + 按项目编号规定动态生成的位号段。
/// 自动来源（装置/类型/专业/区域/固定文本）只读，Manual/Suffix/Sequence 可编辑；
/// 新建/复制时顺序号可自动带出，人工修改后不再自动覆盖。
/// </summary>
public partial class EquipmentEditorViewModel : ObservableObject
{
    private readonly IReadOnlyList<NumberingSegmentDto> _segments;
    private readonly IReadOnlyDictionary<Guid, string> _unitCodeByPbsNodeId;
    private readonly IReadOnlyDictionary<Guid, string> _areaCodeByPbsNodeId;
    private readonly Func<string, string, int, CancellationToken, Task<string?>>? _nextSequenceAsync;
    private readonly bool _useComposedTag;
    private readonly bool _isNewOrCopy;
    private readonly bool _hasUnitCodeSegment;

    /// <summary>载入已有位号期间禁止重拼，避免字段尚未填好就覆盖原值。</summary>
    private bool _suppressRebuild;
    /// <summary>用户是否动过位号相关字段；历史未变位号保存时跳过格式校验。</summary>
    private bool _tagTouched;
    private bool _sequenceManuallyEdited;
    private bool _suppressSequenceEdit;
    private int _sequenceRequestVersion;

    public IReadOnlyList<CodeNameOption> DisciplineOptions => DisciplineCatalog.All;

    /// <summary>PBS 归属字段的显示名：设计端为「所属建筑物」，管理端仍为「所属 PBS」。</summary>
    public string PbsFieldLabel { get; }

    public ObservableCollection<PbsNodeOption> PbsOptions { get; } = new();

    /// <summary>按装置编码过滤后的建筑物下拉视图。</summary>
    public ICollectionView? PbsOptionsView { get; }
    public ObservableCollection<DictionaryItemDto> EquipmentTypes { get; } = new();
    public ObservableCollection<EquipmentTagSegmentRowViewModel> TagSegments { get; } = new();

    [ObservableProperty]
    private string title = "新建设备";

    [ObservableProperty]
    private string editTagNo = string.Empty;

    /// <summary>有编号规定段时按段拼装；否则使用自由位号输入。</summary>
    public bool UseComposedTag => _useComposedTag;
    public bool UsePlainTagInput => !_useComposedTag;

    public string TagComposeHint =>
        "按项目编号规定拼装；自动来源由设备类型/建筑物/专业带出，" +
        "顺序号按位数左补零，Manual/后缀可手工填写。";

    [ObservableProperty]
    private string tagPrefix = string.Empty;

    [ObservableProperty]
    private string editLoopNo = string.Empty;

    [ObservableProperty]
    private string editName = string.Empty;

    [ObservableProperty]
    private string? editTypeCode;

    [ObservableProperty]
    private string editDiscipline = "Instrument";

    /// <summary>专业由设备类型配置决定时锁定，避免与类型定义不一致。</summary>
    [ObservableProperty]
    private bool isDisciplineEditable = true;

    /// <summary>专业为 IT 时没有回路概念，回路号不可填写。</summary>
    public bool IsLoopNoEditable =>
        !string.Equals(EditDiscipline, "IT", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    private Guid? editPbsNodeId;

    [ObservableProperty]
    private string editLocation = string.Empty;

    [ObservableProperty]
    private string editPipeEquipmentNo = string.Empty;

    [ObservableProperty]
    private int editQuantity = 1;

    [ObservableProperty]
    private string editPurpose = string.Empty;

    [ObservableProperty]
    private string editPidDrawingNo = string.Empty;

    [ObservableProperty]
    private string editSpecNo = string.Empty;

    [ObservableProperty]
    private string editSpecPageNo = string.Empty;

    [ObservableProperty]
    private string editLoopDrawingNo = string.Empty;

    [ObservableProperty]
    private string editInstallDrawingNo = string.Empty;

    [ObservableProperty]
    private string editElectricalDrawingNo = string.Empty;

    [ObservableProperty]
    private string editHeatSupplyDrawingNo = string.Empty;

    [ObservableProperty]
    private string editAirSupplyDrawingNo = string.Empty;

    [ObservableProperty]
    private string editLayingDrawingNo = string.Empty;

    [ObservableProperty]
    private string editJunctionBoxDrawingNo = string.Empty;

    [ObservableProperty]
    private string editKeyword = string.Empty;

    [ObservableProperty]
    private string editIoSetting = string.Empty;

    [ObservableProperty]
    private string editIndexNo = string.Empty;

    [ObservableProperty]
    private int editSortOrder;

    [ObservableProperty]
    private string editDescription = string.Empty;

    [ObservableProperty]
    private string editProcessCondition = string.Empty;

    [ObservableProperty]
    private string editSpecification = string.Empty;

    [ObservableProperty]
    private string? errorMessage;

    /// <summary>自动取号的状态提示；按钮点击或自动取号后给出反馈。</summary>
    [ObservableProperty]
    private string? autoSequenceStatus;

    public EquipmentEditorViewModel(EquipmentEditorContext context)
    {
        _segments = (context.NumberingRule?.Segments ?? Array.Empty<NumberingSegmentDto>())
            .OrderBy(x => x.SortOrder)
            .ToList();
        _useComposedTag = _segments.Count > 0;
        _hasUnitCodeSegment = _segments.Any(x =>
            string.Equals(x.Source, NumberingFields.UnitCode, StringComparison.Ordinal));
        _unitCodeByPbsNodeId = context.UnitCodeByPbsNodeId ?? new Dictionary<Guid, string>();
        _areaCodeByPbsNodeId = context.AreaCodeByPbsNodeId ?? new Dictionary<Guid, string>();
        _nextSequenceAsync = context.NextSequenceAsync;
        _isNewOrCopy = context.Equipment is null || context.IsCopy;
        PbsFieldLabel = context.PbsFieldLabel;

        if (_hasUnitCodeSegment && !string.IsNullOrWhiteSpace(context.DefaultUnitCode))
        {
            TagPrefix = context.DefaultUnitCode;
        }

        for (var i = 0; i < _segments.Count; i++)
        {
            var segment = _segments[i];
            var separator = i < _segments.Count - 1 ? segment.Separator ?? string.Empty : string.Empty;
            TagSegments.Add(new EquipmentTagSegmentRowViewModel(segment, separator, this));
        }

        foreach (var option in context.PbsOptions)
        {
            PbsOptions.Add(option);
        }
        foreach (var type in context.EquipmentTypes)
        {
            EquipmentTypes.Add(type);
        }

        PbsOptionsView = CollectionViewSource.GetDefaultView(PbsOptions);

        // 历史数据可能引用了已不存在的类型编码：补一个占位项，避免打开编辑时下拉框清空类型。
        if (context.Equipment?.TypeCode is { Length: > 0 } legacyTypeCode &&
            !EquipmentTypes.Any(x => string.Equals(x.Code, legacyTypeCode, StringComparison.OrdinalIgnoreCase)))
        {
            EquipmentTypes.Add(new DictionaryItemDto(
                Guid.Empty, Guid.Empty, "EQUIPMENT_TYPE", legacyTypeCode,
                "（已不存在的设备类型）", int.MaxValue, true, null));
        }

        if (context.Equipment is null)
        {
            EditPbsNodeId = context.DefaultPbsNodeId
                            ?? PbsOptions.FirstOrDefault(x => x.Id is null)?.Id;
            EditLoopNo = context.DefaultLoopNo ?? string.Empty;
            RefreshAutoValues();
            RebuildTag();
            TriggerAutoSequence();
            return;
        }

        var equipment = context.Equipment;
        Title = context.IsCopy ? "复制设备" : "编辑设备：" + equipment.TagNo;
        EditTagNo = context.IsCopy ? string.Empty : equipment.TagNo;

        // 载入期间先禁止重拼，等字段和现有位号解析完成后再统一生成。
        _suppressRebuild = true;
        try
        {
            EditLoopNo = equipment.LoopNo ?? string.Empty;
            EditName = equipment.Name;
            EditTypeCode = equipment.TypeCode;

            // 设备类型配置了专业时以类型为准，否则沿用设备自身专业。
            if (GetDisciplineFromType(equipment.TypeCode) is null)
            {
                EditDiscipline = equipment.Discipline;
            }

            EditPbsNodeId = equipment.PbsNodeId;
            EditLocation = equipment.Location ?? string.Empty;
            EditPipeEquipmentNo = equipment.PipeEquipmentNo ?? string.Empty;
            EditQuantity = equipment.Quantity;
            EditPurpose = equipment.Purpose ?? string.Empty;
            EditPidDrawingNo = equipment.PidDrawingNo ?? string.Empty;
            EditSpecNo = equipment.SpecNo ?? string.Empty;
            EditSpecPageNo = equipment.SpecPageNo ?? string.Empty;
            EditLoopDrawingNo = equipment.LoopDrawingNo ?? string.Empty;
            EditInstallDrawingNo = equipment.InstallDrawingNo ?? string.Empty;
            EditElectricalDrawingNo = equipment.ElectricalDrawingNo ?? string.Empty;
            EditHeatSupplyDrawingNo = equipment.HeatSupplyDrawingNo ?? string.Empty;
            EditAirSupplyDrawingNo = equipment.AirSupplyDrawingNo ?? string.Empty;
            EditLayingDrawingNo = equipment.LayingDrawingNo ?? string.Empty;
            EditJunctionBoxDrawingNo = equipment.JunctionBoxDrawingNo ?? string.Empty;
            EditKeyword = equipment.Keyword ?? string.Empty;
            EditIoSetting = equipment.IoSetting ?? string.Empty;
            EditIndexNo = equipment.IndexNo ?? string.Empty;
            EditSortOrder = equipment.SortOrder;
            EditDescription = equipment.Description ?? string.Empty;
            EditProcessCondition = equipment.ProcessCondition ?? string.Empty;
            EditSpecification = equipment.Specification ?? string.Empty;
        }
        finally
        {
            _suppressRebuild = false;
        }

        RefreshAutoValues();

        if (!_useComposedTag)
        {
            return;
        }

        if (context.IsCopy)
        {
            _tagTouched = true;
            RebuildTag();
            TriggerAutoSequence();
            return;
        }

        // 编辑：按段反解析；历史位号不符合规则时保留原值，改其他字段仍可保存。
        _tagTouched = false;
        _suppressRebuild = true;
        try
        {
            TryFillSegments(equipment.TagNo);
        }
        finally
        {
            _suppressRebuild = false;
        }

        EditTagNo = equipment.TagNo;
    }

    /// <summary>选择设备类型后自动带出专业并锁定；类型未配置专业时保留手工选择。</summary>
    partial void OnEditTypeCodeChanged(string? value)
    {
        var discipline = GetDisciplineFromType(value);
        if (discipline is null)
        {
            IsDisciplineEditable = true;
        }
        else
        {
            EditDiscipline = discipline;
            IsDisciplineEditable = false;
        }

        if (_suppressRebuild)
        {
            return;
        }

        _tagTouched = true;
        RefreshAutoValues();
        RebuildTag();
        TriggerAutoSequence();
    }

    private string? GetDisciplineFromType(string? typeCode)
    {
        var type = EquipmentTypes.FirstOrDefault(x => x.Code == typeCode);
        return type is null
            ? null
            : type.Discipline ?? DictionaryItemExtras.GetDiscipline(type.ExtraJson);
    }

    partial void OnEditDisciplineChanged(string value)
    {
        OnPropertyChanged(nameof(IsLoopNoEditable));

        // 切到 IT 时清空残留回路号，避免把仪表回路带进 IT 设备。
        if (!IsLoopNoEditable)
        {
            EditLoopNo = string.Empty;
        }

        if (_suppressRebuild)
        {
            return;
        }

        _tagTouched = true;
        RefreshAutoValues();
        RebuildTag();
    }

    partial void OnEditPbsNodeIdChanged(Guid? value)
    {
        if (_hasUnitCodeSegment)
        {
            var oldSuppress = _suppressRebuild;
            _suppressRebuild = true;
            try
            {
                TagPrefix = value is Guid id && _unitCodeByPbsNodeId.TryGetValue(id, out var code)
                    ? code
                    : string.Empty;
            }
            finally
            {
                _suppressRebuild = oldSuppress;
            }
        }

        if (_suppressRebuild)
        {
            return;
        }

        _tagTouched = true;
        RefreshAutoValues();
        RebuildTag();
        TriggerAutoSequence();
    }

    partial void OnTagPrefixChanged(string value)
    {
        if (_suppressRebuild)
        {
            return;
        }

        _tagTouched = true;
        RefreshAutoValues();
        RebuildTag();
    }

    private string AreaCode =>
        EditPbsNodeId is Guid id && _areaCodeByPbsNodeId.TryGetValue(id, out var code)
            ? code
            : string.Empty;

    private void RefreshAutoValues()
    {
        foreach (var row in TagSegments)
        {
            var value = row.Source switch
            {
                NumberingFields.UnitCode => TagPrefix,
                NumberingFields.EquipmentTypeCode => EditTypeCode ?? string.Empty,
                NumberingFields.Discipline => EditDiscipline,
                NumberingFields.Area => AreaCode,
                NumberingFields.FixedText => row.Segment.FixedText ?? string.Empty,
                _ => row.DisplayValue
            };

            row.DisplayValue = value;
        }
    }

    private string? ResolveSegmentValue(NumberingSegmentDto segment)
    {
        var row = TagSegments.FirstOrDefault(x => ReferenceEquals(x.Segment, segment));
        return row is null
            ? null
            : row.IsEditable
                ? row.Value
                : row.DisplayValue;
    }

    private string ComposeTag()
    {
        RefreshAutoValues();
        return EquipmentTagFormat.Compose(_segments, ResolveSegmentValue);
    }

    private string? ExpectedSegmentValue(NumberingSegmentDto segment) => segment.Source switch
    {
        NumberingFields.UnitCode => TagPrefix,
        NumberingFields.EquipmentTypeCode => EditTypeCode,
        NumberingFields.Discipline => EditDiscipline,
        NumberingFields.Area => AreaCode,
        NumberingFields.FixedText => segment.FixedText,
        _ => null
    };

    private void RebuildTag()
    {
        if (_suppressRebuild || !_useComposedTag)
        {
            return;
        }

        var composed = ComposeTag();
        if (_isNewOrCopy || _tagTouched)
        {
            EditTagNo = composed;
        }
    }

    /// <summary>把已有位号按当前规则拆回各段；不符合规则时返回 false，由调用方保留原值。</summary>
    private bool TryFillSegments(string tagNo)
    {
        if (_segments.Count == 0)
        {
            return false;
        }

        RefreshAutoValues();
        var result = EquipmentTagFormat.Parse(tagNo, _segments, ExpectedSegmentValue);
        if (!result.IsValid)
        {
            return false;
        }

        for (var i = 0; i < TagSegments.Count && i < result.Values.Count; i++)
        {
            var row = TagSegments[i];
            var value = result.Values[i] ?? string.Empty;
            if (row.IsEditable)
            {
                row.Value = value;
            }
            else
            {
                row.DisplayValue = value;
            }
        }

        _tagTouched = false;
        return true;
    }

    internal void OnSegmentValueChanged(EquipmentTagSegmentRowViewModel row)
    {
        if (_suppressRebuild)
        {
            return;
        }

        if (row.IsSequence && !_suppressSequenceEdit)
        {
            _sequenceManuallyEdited = true;
        }

        _tagTouched = true;
        RebuildTag();

        if (!row.IsSequence)
        {
            TriggerAutoSequence();
        }
    }

    /// <summary>人工点击「自动」：重新按当前前缀/后缀取下一号。</summary>
    [RelayCommand]
    private void AutoSequence()
    {
        _sequenceManuallyEdited = false;

        if (string.IsNullOrWhiteSpace(EditTypeCode))
        {
            AutoSequenceStatus = "请先选择设备类型";
            return;
        }
        if (_nextSequenceAsync is null || TagSegments.All(x => !x.IsSequence))
        {
            AutoSequenceStatus = "当前编号规定不支持自动取号";
            return;
        }

        AutoSequenceStatus = "正在取号…";
        TriggerAutoSequence();
    }

    private void TriggerAutoSequence()
    {
        if (!_isNewOrCopy || _nextSequenceAsync is null || _sequenceManuallyEdited)
        {
            return;
        }

        var sequenceRow = TagSegments.FirstOrDefault(x => x.IsSequence);
        if (sequenceRow is null || sequenceRow.Length <= 0)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(EditTypeCode))
        {
            return;
        }

        RefreshAutoValues();
        if (!EquipmentTagFormat.TrySplitAroundSequence(
                _segments,
                ResolveSegmentValue,
                out var prefix,
                out var suffix))
        {
            return;
        }

        var version = ++_sequenceRequestVersion;
        _ = FetchSequenceAsync(version, sequenceRow, prefix, suffix);
    }

    private async Task FetchSequenceAsync(
        int version,
        EquipmentTagSegmentRowViewModel sequenceRow,
        string prefix,
        string suffix)
    {
        try
        {
            var sequence = await _nextSequenceAsync!(
                prefix,
                suffix,
                sequenceRow.Length,
                CancellationToken.None);

            if (sequence is null ||
                version != _sequenceRequestVersion ||
                _sequenceManuallyEdited)
            {
                return;
            }

            _suppressSequenceEdit = true;
            try
            {
                sequenceRow.Value = sequence;
            }
            finally
            {
                _suppressSequenceEdit = false;
            }

            AutoSequenceStatus = $"已取号 {sequence}";
        }
        catch
        {
            // 自动取号失败不阻断录入；用户可点「自动」重试。
            AutoSequenceStatus = "取号失败，可手动填写顺序号";
        }
    }

    public bool TryBuild(out EquipmentUpsertRequest? result, out string? error)
    {
        result = null;
        error = null;

        if (_useComposedTag)
        {
            if (_isNewOrCopy || _tagTouched)
            {
                if (_segments.Any(x => x.Source == NumberingFields.EquipmentTypeCode) &&
                    string.IsNullOrWhiteSpace(EditTypeCode))
                {
                    error = "请选择设备类型";
                    return false;
                }

                var composed = ComposeTag();
                EditTagNo = composed;

                var sequenceRow = TagSegments.FirstOrDefault(x => x.IsSequence);
                if (sequenceRow is not null && string.IsNullOrWhiteSpace(sequenceRow.Value))
                {
                    error = "请填写顺序号";
                    return false;
                }

                var tagError = EquipmentTagFormat.Validate(composed, _segments, ExpectedSegmentValue);
                if (tagError is not null)
                {
                    error = tagError;
                    return false;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(EditTagNo))
        {
            error = "设备位号不能为空";
            return false;
        }

        result = new EquipmentUpsertRequest
        {
            PbsNodeId = EditPbsNodeId,
            TagNo = EditTagNo.Trim(),
            LoopNo = IsLoopNoEditable ? NullIfEmpty(EditLoopNo) : null,
            Name = EditName.Trim(),
            TypeCode = NullIfEmpty(EditTypeCode),
            Discipline = EditDiscipline,
            Location = NullIfEmpty(EditLocation),
            PipeEquipmentNo = NullIfEmpty(EditPipeEquipmentNo),
            Quantity = EditQuantity > 0 ? EditQuantity : 1,
            Purpose = NullIfEmpty(EditPurpose),
            PidDrawingNo = NullIfEmpty(EditPidDrawingNo),
            SpecNo = NullIfEmpty(EditSpecNo),
            SpecPageNo = NullIfEmpty(EditSpecPageNo),
            LoopDrawingNo = NullIfEmpty(EditLoopDrawingNo),
            InstallDrawingNo = NullIfEmpty(EditInstallDrawingNo),
            ElectricalDrawingNo = NullIfEmpty(EditElectricalDrawingNo),
            HeatSupplyDrawingNo = NullIfEmpty(EditHeatSupplyDrawingNo),
            AirSupplyDrawingNo = NullIfEmpty(EditAirSupplyDrawingNo),
            LayingDrawingNo = NullIfEmpty(EditLayingDrawingNo),
            JunctionBoxDrawingNo = NullIfEmpty(EditJunctionBoxDrawingNo),
            Keyword = NullIfEmpty(EditKeyword),
            IoSetting = NullIfEmpty(EditIoSetting),
            IndexNo = NullIfEmpty(EditIndexNo),
            SortOrder = EditSortOrder,
            Description = NullIfEmpty(EditDescription),
            ProcessCondition = NullIfEmpty(EditProcessCondition),
            Specification = NullIfEmpty(EditSpecification)
        };
        return true;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
