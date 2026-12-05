using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using WinDesign.Contracts.Numbering;
using WinDesign.Domain.Entities;

namespace WinDesign.Infrastructure;

/// <summary>
/// 骨架阶段使用 EnsureCreated，已有数据库不会自动补建新表。
/// 这里用幂等的 CREATE TABLE IF NOT EXISTS 为电信统计模块补齐表结构，
/// SQLite / PostgreSQL 各自提供对应方言。
/// </summary>
public static class DatabaseSchemaUpgrader
{
    public static async Task EnsureAsync(WinDesignDbContext db, CancellationToken ct = default)
    {
        // 早期编号规定是系统级单条（无 ProjectId），且尚未产生业务数据；
        // 检测到旧结构时直接重建为项目级结构。
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                "SELECT \"ProjectId\" FROM \"numbering_rules\" LIMIT 1", ct);
        }
        catch (DbException)
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"numbering_rules\"", ct);
        }

        var script = db.Database.IsNpgsql() ? PostgresScript : SqliteScript;

        foreach (var statement in script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            await db.Database.ExecuteSqlRawAsync(statement, ct);
        }

        // 字段长度是后加的能力：旧表已有数据时只补列，不重建。
        await EnsureColumnAsync(db, "PrefixLength", 4, ct);
        await EnsureColumnAsync(db, "TypeLength", 5, ct);
        await EnsureColumnAsync(db, "SequenceLength", 4, ct);
        await EnsureColumnAsync(db, "SuffixLength", 1, ct);

        // 旧列补齐后，把旧的固定四段规则迁移成有序段（幂等）。
        await MigrateNumberingRuleSegmentsAsync(db, ct);

        // 设备样本改为「专业 + 设备类型」后新增的两列；旧库补空列，数据由 Seeder 回填。
        await EnsureSwitchModelColumnAsync(db, "Discipline", ct);
        await EnsureSwitchModelColumnAsync(db, "TypeCode", ct);

        // 规格书的模板绑定与必填快照；旧库只补空列，历史规格书保持“手工规格书”语义。
        var uuidType = db.Database.IsNpgsql() ? "uuid NULL" : "TEXT NULL";
        await EnsureEquipmentSpecColumnAsync(db, "TemplateId", uuidType, ct);
        await EnsureEquipmentSpecColumnAsync(db, "TemplateCode", "TEXT NULL", ct);
        await EnsureEquipmentSpecColumnAsync(db, "RequiredKeysJson", "TEXT NULL", ct);

        // 规格书参数引用通用选项字典；旧库补空列后由 Seeder 迁移现有 OptionsJson。
        await EnsureTableColumnAsync(db, "spec_parameters", "OptionDictionaryId", uuidType, ct);

        // 模板字段的「允许自定义值」开关；旧模板默认只能选字典值。
        await EnsureTableColumnAsync(db, "spec_template_parameters", "AllowCustomValue",
            db.Database.IsNpgsql()
                ? "boolean NOT NULL DEFAULT false"
                : "INTEGER NOT NULL DEFAULT 0", ct);
    }


    /// <summary>
    /// 旧固定四段规则迁移为有序段：每个没有段配置的规则生成前缀/类型/顺序号/后缀四段。
    /// 旧固定后缀文本不再参与位号，后缀长度保留为每台设备的可输入上限。
    /// </summary>
    private static async Task MigrateNumberingRuleSegmentsAsync(
        WinDesignDbContext db,
        CancellationToken ct)
    {
        var rules = await db.NumberingRules
            .Include(x => x.Segments)
            .ToListAsync(ct);

        foreach (var rule in rules.Where(x => x.Segments.Count == 0))
        {
            var order = 1;

            if (rule.PrefixLength > 0)
            {
                var source = string.Equals(rule.PrefixField, NumberingFields.UnitCode, StringComparison.Ordinal)
                    ? NumberingFields.UnitCode
                    : NumberingFields.Manual;
                db.NumberingRuleSegments.Add(new NumberingRuleSegment
                {
                    RuleId = rule.Id,
                    SortOrder = order++,
                    Source = source,
                    Separator = rule.PrefixSeparator,
                    Length = rule.PrefixLength
                });
            }

            if (rule.TypeLength > 0)
            {
                var source = string.Equals(
                        rule.EquipmentTypeField,
                        NumberingFields.EquipmentTypeCode,
                        StringComparison.Ordinal)
                    ? NumberingFields.EquipmentTypeCode
                    : NumberingFields.Manual;
                db.NumberingRuleSegments.Add(new NumberingRuleSegment
                {
                    RuleId = rule.Id,
                    SortOrder = order++,
                    Source = source,
                    Separator = rule.TypeSeparator,
                    Length = rule.TypeLength
                });
            }

            if (rule.SequenceLength > 0)
            {
                db.NumberingRuleSegments.Add(new NumberingRuleSegment
                {
                    RuleId = rule.Id,
                    SortOrder = order++,
                    Source = NumberingFields.Sequence,
                    Separator = string.Empty,
                    Length = rule.SequenceLength
                });
            }

            if (rule.SuffixLength > 0)
            {
                db.NumberingRuleSegments.Add(new NumberingRuleSegment
                {
                    RuleId = rule.Id,
                    SortOrder = order,
                    Source = NumberingFields.Suffix,
                    Separator = string.Empty,
                    Length = rule.SuffixLength
                });
            }
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task EnsureTableColumnAsync(
        WinDesignDbContext db,
        string table,
        string column,
        string sqlType,
        CancellationToken ct)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                $"SELECT \"{column}\" FROM \"{table}\" LIMIT 1", ct);
        }
        catch (DbException)
        {
            await db.Database.ExecuteSqlRawAsync(
                $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {sqlType}", ct);
        }
    }

    private static async Task EnsureEquipmentSpecColumnAsync(
        WinDesignDbContext db,
        string column,
        string sqlType,
        CancellationToken ct)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                $"SELECT \"{column}\" FROM \"equipment_specs\" LIMIT 1", ct);
        }
        catch (DbException)
        {
            await db.Database.ExecuteSqlRawAsync(
                $"ALTER TABLE \"equipment_specs\" ADD COLUMN \"{column}\" {sqlType}", ct);
        }
    }

    private static async Task EnsureSwitchModelColumnAsync(
        WinDesignDbContext db,
        string column,
        CancellationToken ct)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                $"SELECT \"{column}\" FROM \"switch_models\" LIMIT 1", ct);
        }
        catch (DbException)
        {
            // SQLite 与 PostgreSQL 都接受 TEXT NULL。
            await db.Database.ExecuteSqlRawAsync(
                $"ALTER TABLE \"switch_models\" ADD COLUMN \"{column}\" TEXT NULL", ct);
        }
    }

    private static async Task EnsureColumnAsync(
        WinDesignDbContext db,
        string column,
        int defaultValue,
        CancellationToken ct)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                $"SELECT \"{column}\" FROM \"numbering_rules\" LIMIT 1", ct);
        }
        catch (DbException)
        {
            await db.Database.ExecuteSqlRawAsync(
                $"ALTER TABLE \"numbering_rules\" ADD COLUMN \"{column}\" INTEGER NOT NULL DEFAULT {defaultValue}", ct);
        }
    }

    private const string SqliteScript = """
        CREATE TABLE IF NOT EXISTS "switch_models" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_switch_models" PRIMARY KEY,
            "Code" TEXT NOT NULL,
            "Name" TEXT NOT NULL,
            "SwitchType" TEXT NOT NULL,
            "Discipline" TEXT NULL,
            "TypeCode" TEXT NULL,
            "ElectricalPorts" INTEGER NOT NULL,
            "UplinkPorts" INTEGER NULL,
            "IsActive" INTEGER NOT NULL,
            "SortOrder" INTEGER NOT NULL,
            "Remark" TEXT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_switch_models_Code" ON "switch_models" ("Code");

        CREATE TABLE IF NOT EXISTS "telecom_rooms" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_telecom_rooms" PRIMARY KEY,
            "ProjectId" TEXT NOT NULL,
            "PbsNodeId" TEXT NOT NULL,
            "Floor" TEXT NOT NULL,
            "Code" TEXT NOT NULL,
            "Name" TEXT NOT NULL,
            "DataPointCount" INTEGER NOT NULL,
            "PhonePointCount" INTEGER NOT NULL,
            "ApCount" INTEGER NOT NULL,
            "SortOrder" INTEGER NOT NULL,
            "Remark" TEXT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL,
            CONSTRAINT "FK_telecom_rooms_projects_ProjectId" FOREIGN KEY ("ProjectId")
                REFERENCES "projects" ("Id") ON DELETE CASCADE,
            CONSTRAINT "FK_telecom_rooms_pbs_nodes_PbsNodeId" FOREIGN KEY ("PbsNodeId")
                REFERENCES "pbs_nodes" ("Id") ON DELETE RESTRICT
        );

        CREATE INDEX IF NOT EXISTS "IX_telecom_rooms_ProjectId_PbsNodeId_Floor_Code"
            ON "telecom_rooms" ("ProjectId", "PbsNodeId", "Floor", "Code");
        CREATE INDEX IF NOT EXISTS "IX_telecom_rooms_PbsNodeId" ON "telecom_rooms" ("PbsNodeId");

        CREATE TABLE IF NOT EXISTS "numbering_rules" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_numbering_rules" PRIMARY KEY,
            "ProjectId" TEXT NOT NULL,
            "PrefixField" TEXT NOT NULL,
            "PrefixSeparator" TEXT NOT NULL,
            "PrefixLength" INTEGER NOT NULL,
            "EquipmentTypeField" TEXT NOT NULL,
            "TypeSeparator" TEXT NOT NULL,
            "TypeLength" INTEGER NOT NULL,
            "SequenceLength" INTEGER NOT NULL,
            "Suffix" TEXT NOT NULL,
            "SuffixLength" INTEGER NOT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL,
            CONSTRAINT "FK_numbering_rules_projects_ProjectId" FOREIGN KEY ("ProjectId")
                REFERENCES "projects" ("Id") ON DELETE CASCADE
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_numbering_rules_ProjectId"
            ON "numbering_rules" ("ProjectId");

        CREATE TABLE IF NOT EXISTS "numbering_rule_segments" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_numbering_rule_segments" PRIMARY KEY,
            "RuleId" TEXT NOT NULL,
            "SortOrder" INTEGER NOT NULL,
            "Source" TEXT NOT NULL,
            "Separator" TEXT NOT NULL,
            "Length" INTEGER NOT NULL,
            "FixedText" TEXT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL,
            CONSTRAINT "FK_numbering_rule_segments_numbering_rules_RuleId" FOREIGN KEY ("RuleId")
                REFERENCES "numbering_rules" ("Id") ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS "IX_numbering_rule_segments_RuleId_SortOrder"
            ON "numbering_rule_segments" ("RuleId", "SortOrder");

        CREATE TABLE IF NOT EXISTS "spec_parameters" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_spec_parameters" PRIMARY KEY,
            "Code" TEXT NOT NULL,
            "Name" TEXT NOT NULL,
            "ValueType" TEXT NOT NULL,
            "Unit" TEXT NULL,
            "OptionsJson" TEXT NULL,
            "DefaultValue" TEXT NULL,
            "Description" TEXT NULL,
            "SortOrder" INTEGER NOT NULL,
            "IsActive" INTEGER NOT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_spec_parameters_Code"
            ON "spec_parameters" ("Code");

        CREATE TABLE IF NOT EXISTS "spec_templates" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_spec_templates" PRIMARY KEY,
            "Code" TEXT NOT NULL,
            "Name" TEXT NOT NULL,
            "Discipline" TEXT NULL,
            "EquipmentTypeCode" TEXT NULL,
            "Version" INTEGER NOT NULL,
            "IsActive" INTEGER NOT NULL,
            "Description" TEXT NULL,
            "SortOrder" INTEGER NOT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_spec_templates_Code"
            ON "spec_templates" ("Code");

        CREATE TABLE IF NOT EXISTS "spec_template_parameters" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_spec_template_parameters" PRIMARY KEY,
            "TemplateId" TEXT NOT NULL,
            "ParameterId" TEXT NOT NULL,
            "IsRequired" INTEGER NOT NULL,
            "AllowCustomValue" INTEGER NOT NULL,
            "DefaultValueOverride" TEXT NULL,
            "SortOrder" INTEGER NOT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL,
            CONSTRAINT "FK_spec_template_parameters_spec_templates_TemplateId" FOREIGN KEY ("TemplateId")
                REFERENCES "spec_templates" ("Id") ON DELETE CASCADE,
            CONSTRAINT "FK_spec_template_parameters_spec_parameters_ParameterId" FOREIGN KEY ("ParameterId")
                REFERENCES "spec_parameters" ("Id") ON DELETE RESTRICT
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_spec_template_parameters_TemplateId_ParameterId"
            ON "spec_template_parameters" ("TemplateId", "ParameterId");
        CREATE INDEX IF NOT EXISTS "IX_spec_template_parameters_ParameterId"
            ON "spec_template_parameters" ("ParameterId");

        CREATE TABLE IF NOT EXISTS "option_dictionaries" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_option_dictionaries" PRIMARY KEY,
            "Code" TEXT NOT NULL,
            "Name" TEXT NOT NULL,
            "Description" TEXT NULL,
            "IsSystem" INTEGER NOT NULL,
            "IsActive" INTEGER NOT NULL,
            "SortOrder" INTEGER NOT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_option_dictionaries_Code"
            ON "option_dictionaries" ("Code");

        CREATE TABLE IF NOT EXISTS "option_dictionary_items" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_option_dictionary_items" PRIMARY KEY,
            "DictionaryId" TEXT NOT NULL,
            "Value" TEXT NOT NULL,
            "SortOrder" INTEGER NOT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL,
            CONSTRAINT "FK_option_dictionary_items_option_dictionaries_DictionaryId"
                FOREIGN KEY ("DictionaryId") REFERENCES "option_dictionaries" ("Id")
                ON DELETE CASCADE
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_option_dictionary_items_DictionaryId_Value"
            ON "option_dictionary_items" ("DictionaryId", "Value");
        CREATE INDEX IF NOT EXISTS "IX_option_dictionary_items_DictionaryId"
            ON "option_dictionary_items" ("DictionaryId")
        """;

    private const string PostgresScript = """
        CREATE TABLE IF NOT EXISTS "switch_models" (
            "Id" uuid NOT NULL CONSTRAINT "PK_switch_models" PRIMARY KEY,
            "Code" text NOT NULL,
            "Name" text NOT NULL,
            "SwitchType" text NOT NULL,
            "Discipline" text NULL,
            "TypeCode" text NULL,
            "ElectricalPorts" integer NOT NULL,
            "UplinkPorts" integer NULL,
            "IsActive" boolean NOT NULL,
            "SortOrder" integer NOT NULL,
            "Remark" text NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_switch_models_Code" ON "switch_models" ("Code");

        CREATE TABLE IF NOT EXISTS "telecom_rooms" (
            "Id" uuid NOT NULL CONSTRAINT "PK_telecom_rooms" PRIMARY KEY,
            "ProjectId" uuid NOT NULL,
            "PbsNodeId" uuid NOT NULL,
            "Floor" text NOT NULL,
            "Code" text NOT NULL,
            "Name" text NOT NULL,
            "DataPointCount" integer NOT NULL,
            "PhonePointCount" integer NOT NULL,
            "ApCount" integer NOT NULL,
            "SortOrder" integer NOT NULL,
            "Remark" text NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL,
            CONSTRAINT "FK_telecom_rooms_projects_ProjectId" FOREIGN KEY ("ProjectId")
                REFERENCES "projects" ("Id") ON DELETE CASCADE,
            CONSTRAINT "FK_telecom_rooms_pbs_nodes_PbsNodeId" FOREIGN KEY ("PbsNodeId")
                REFERENCES "pbs_nodes" ("Id") ON DELETE RESTRICT
        );

        CREATE INDEX IF NOT EXISTS "IX_telecom_rooms_ProjectId_PbsNodeId_Floor_Code"
            ON "telecom_rooms" ("ProjectId", "PbsNodeId", "Floor", "Code");
        CREATE INDEX IF NOT EXISTS "IX_telecom_rooms_PbsNodeId" ON "telecom_rooms" ("PbsNodeId");

        CREATE TABLE IF NOT EXISTS "numbering_rules" (
            "Id" uuid NOT NULL CONSTRAINT "PK_numbering_rules" PRIMARY KEY,
            "ProjectId" uuid NOT NULL,
            "PrefixField" text NOT NULL,
            "PrefixSeparator" text NOT NULL,
            "PrefixLength" integer NOT NULL,
            "EquipmentTypeField" text NOT NULL,
            "TypeSeparator" text NOT NULL,
            "TypeLength" integer NOT NULL,
            "SequenceLength" integer NOT NULL,
            "Suffix" text NOT NULL,
            "SuffixLength" integer NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL,
            CONSTRAINT "FK_numbering_rules_projects_ProjectId" FOREIGN KEY ("ProjectId")
                REFERENCES "projects" ("Id") ON DELETE CASCADE
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_numbering_rules_ProjectId"
            ON "numbering_rules" ("ProjectId");

        CREATE TABLE IF NOT EXISTS "numbering_rule_segments" (
            "Id" uuid NOT NULL CONSTRAINT "PK_numbering_rule_segments" PRIMARY KEY,
            "RuleId" uuid NOT NULL,
            "SortOrder" integer NOT NULL,
            "Source" text NOT NULL,
            "Separator" text NOT NULL,
            "Length" integer NOT NULL,
            "FixedText" text NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL,
            CONSTRAINT "FK_numbering_rule_segments_numbering_rules_RuleId" FOREIGN KEY ("RuleId")
                REFERENCES "numbering_rules" ("Id") ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS "IX_numbering_rule_segments_RuleId_SortOrder"
            ON "numbering_rule_segments" ("RuleId", "SortOrder");

        CREATE TABLE IF NOT EXISTS "spec_parameters" (
            "Id" uuid NOT NULL CONSTRAINT "PK_spec_parameters" PRIMARY KEY,
            "Code" text NOT NULL,
            "Name" text NOT NULL,
            "ValueType" text NOT NULL,
            "Unit" text NULL,
            "OptionsJson" text NULL,
            "DefaultValue" text NULL,
            "Description" text NULL,
            "SortOrder" integer NOT NULL,
            "IsActive" boolean NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_spec_parameters_Code"
            ON "spec_parameters" ("Code");

        CREATE TABLE IF NOT EXISTS "spec_templates" (
            "Id" uuid NOT NULL CONSTRAINT "PK_spec_templates" PRIMARY KEY,
            "Code" text NOT NULL,
            "Name" text NOT NULL,
            "Discipline" text NULL,
            "EquipmentTypeCode" text NULL,
            "Version" integer NOT NULL,
            "IsActive" boolean NOT NULL,
            "Description" text NULL,
            "SortOrder" integer NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_spec_templates_Code"
            ON "spec_templates" ("Code");

        CREATE TABLE IF NOT EXISTS "spec_template_parameters" (
            "Id" uuid NOT NULL CONSTRAINT "PK_spec_template_parameters" PRIMARY KEY,
            "TemplateId" uuid NOT NULL,
            "ParameterId" uuid NOT NULL,
            "IsRequired" boolean NOT NULL,
            "AllowCustomValue" boolean NOT NULL,
            "DefaultValueOverride" text NULL,
            "SortOrder" integer NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL,
            CONSTRAINT "FK_spec_template_parameters_spec_templates_TemplateId" FOREIGN KEY ("TemplateId")
                REFERENCES "spec_templates" ("Id") ON DELETE CASCADE,
            CONSTRAINT "FK_spec_template_parameters_spec_parameters_ParameterId" FOREIGN KEY ("ParameterId")
                REFERENCES "spec_parameters" ("Id") ON DELETE RESTRICT
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_spec_template_parameters_TemplateId_ParameterId"
            ON "spec_template_parameters" ("TemplateId", "ParameterId");
        CREATE INDEX IF NOT EXISTS "IX_spec_template_parameters_ParameterId"
            ON "spec_template_parameters" ("ParameterId");

        CREATE TABLE IF NOT EXISTS "option_dictionaries" (
            "Id" uuid NOT NULL CONSTRAINT "PK_option_dictionaries" PRIMARY KEY,
            "Code" text NOT NULL,
            "Name" text NOT NULL,
            "Description" text NULL,
            "IsSystem" boolean NOT NULL,
            "IsActive" boolean NOT NULL,
            "SortOrder" integer NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_option_dictionaries_Code"
            ON "option_dictionaries" ("Code");

        CREATE TABLE IF NOT EXISTS "option_dictionary_items" (
            "Id" uuid NOT NULL CONSTRAINT "PK_option_dictionary_items" PRIMARY KEY,
            "DictionaryId" uuid NOT NULL,
            "Value" text NOT NULL,
            "SortOrder" integer NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL,
            CONSTRAINT "FK_option_dictionary_items_option_dictionaries_DictionaryId"
                FOREIGN KEY ("DictionaryId") REFERENCES "option_dictionaries" ("Id")
                ON DELETE CASCADE
        );

        CREATE UNIQUE INDEX IF NOT EXISTS "IX_option_dictionary_items_DictionaryId_Value"
            ON "option_dictionary_items" ("DictionaryId", "Value");
        CREATE INDEX IF NOT EXISTS "IX_option_dictionary_items_DictionaryId"
            ON "option_dictionary_items" ("DictionaryId")
        """;
}
