namespace WinDesign.Domain;

public enum ProjectStatus
{
    Active = 0,
    Archived = 1,
    Completed = 2
}

public enum Discipline
{
    Instrument = 0,
    Telecom = 1,
    IT = 2
}

/// <summary>
/// 规格书参数值类型。存储为字符串；除 Option 外都只是编辑提示，
/// 设计端填值不强制按类型解析（量程等参数常写成 "0~1.6MPa" 这样的文本）。
/// </summary>
public enum SpecParameterValueType
{
    Text = 0,
    Number = 1,
    Boolean = 2,
    Option = 3
}

public enum PbsNodeType
{
    Root = 0,
    Area = 1,
    Unit = 2,
    System = 3,
    SubSystem = 4,
    Equipment = 5,
    Loop = 6,
    Building = 7
}

/// <summary>
/// 旧版设备样本类别，仅用于兼容既有数据库列。
/// 新逻辑改用「专业 + 设备类型编码」，设计端不再按该枚举过滤样本。
/// </summary>
public enum SwitchType
{
    Access = 0,
    PoE = 1,
    Cabinet = 2,
    Other = 3
}
