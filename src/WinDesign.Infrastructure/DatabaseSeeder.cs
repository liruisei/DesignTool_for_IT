using Microsoft.EntityFrameworkCore;
using WinDesign.Contracts.Dictionaries;
using WinDesign.Contracts.OptionDictionaries;
using WinDesign.Contracts.Permissions;
using WinDesign.Contracts.SpecTemplates;
using WinDesign.Domain;
using WinDesign.Domain.Entities;

namespace WinDesign.Infrastructure;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(WinDesignDbContext db, CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(ct))
        {
            return;
        }

        var permissions = PermissionCatalog.Modules
            .SelectMany(module => PermissionCatalog.Actions.Select(action => new Permission
            {
                Code = PermissionCatalog.Code(module.Code, action.Code),
                Name = PermissionCatalog.DisplayName(module.Code, action.Code),
                Module = module.Name
            }))
            .ToList();
        db.Permissions.AddRange(permissions);

        var adminRole = new Role { Code = "Admin", Name = "系统管理员", Description = "全部权限", IsSystem = true };
        var designerRole = new Role { Code = "Designer", Name = "设计人员", Description = "项目与设计数据维护", IsSystem = true };
        var viewerRole = new Role { Code = "Viewer", Name = "只读用户", Description = "只读访问", IsSystem = true };
        db.Roles.AddRange(adminRole, designerRole, viewerRole);

        foreach (var permission in permissions)
        {
            db.RolePermissions.Add(new RolePermission { RoleId = adminRole.Id, PermissionId = permission.Id });

            if (IsDesignerDefault(permission.Code))
            {
                db.RolePermissions.Add(new RolePermission { RoleId = designerRole.Id, PermissionId = permission.Id });
            }
            if (permission.Code.EndsWith(".read", StringComparison.Ordinal))
            {
                db.RolePermissions.Add(new RolePermission { RoleId = viewerRole.Id, PermissionId = permission.Id });
            }
        }

        var admin = new User
        {
            UserName = "admin",
            DisplayName = "系统管理员",
            Email = "admin@windesign.local",
            PasswordHash = PasswordHasher.Hash("admin123"),
            IsSystemAdmin = true
        };
        var designer = new User
        {
            UserName = "designer",
            DisplayName = "设计工程师",
            Email = "designer@windesign.local",
            PasswordHash = PasswordHasher.Hash("designer123")
        };
        var viewer = new User
        {
            UserName = "viewer",
            DisplayName = "只读用户",
            Email = "viewer@windesign.local",
            PasswordHash = PasswordHasher.Hash("viewer123")
        };
        db.Users.AddRange(admin, designer, viewer);
        db.UserRoles.AddRange(
            new UserRole { UserId = admin.Id, RoleId = adminRole.Id },
            new UserRole { UserId = designer.Id, RoleId = designerRole.Id },
            new UserRole { UserId = viewer.Id, RoleId = viewerRole.Id });

        // 工厂（PBS 根节点）；一个工厂可以承载多个项目。
        var plantA = new Plant
        {
            Code = "PLANT-A",
            Name = "某石化厂",
            ClientName = "示范客户",
            Location = "华东",
            Description = "演示工厂：包含常减压等装置。"
        };
        var plantB = new Plant
        {
            Code = "PLANT-B",
            Name = "某 LNG 接收站",
            ClientName = "示范客户",
            Location = "华南",
            Description = "演示工厂：电信及 IT 设计。"
        };
        db.Plants.AddRange(plantA, plantB);

        var project1 = new Project
        {
            PlantId = plantA.Id,
            Code = "DEMO-001",
            Name = "某石化仪表改造项目",
            ClientName = "示范客户",
            Phase = "详细设计",
            Status = ProjectStatus.Active,
            OwnerUserId = admin.Id,
            Description = "演示项目：仪表、电信与 IT 一体化设计。"
        };
        var project2 = new Project
        {
            PlantId = plantA.Id,
            Code = "DEMO-002",
            Name = "常减压装置扩能改造",
            ClientName = "示范客户",
            Phase = "基础设计",
            Status = ProjectStatus.Active,
            OwnerUserId = designer.Id,
            Description = "同一工厂下的第二个项目，与 DEMO-001 共享设备。"
        };
        var project3 = new Project
        {
            PlantId = plantB.Id,
            Code = "DEMO-003",
            Name = "LNG 接收站电信设计",
            ClientName = "示范客户",
            Phase = "基础设计",
            Status = ProjectStatus.Active,
            OwnerUserId = designer.Id,
            Description = "演示项目：电信及 IT 设计。"
        };
        db.Projects.AddRange(project1, project2, project3);
        db.ProjectMembers.AddRange(
            new ProjectMember { ProjectId = project1.Id, UserId = admin.Id, RoleInProject = "Manager" },
            new ProjectMember { ProjectId = project1.Id, UserId = designer.Id, RoleInProject = "Designer" },
            new ProjectMember { ProjectId = project1.Id, UserId = viewer.Id, RoleInProject = "Viewer" },
            new ProjectMember { ProjectId = project2.Id, UserId = designer.Id, RoleInProject = "Manager" },
            new ProjectMember { ProjectId = project3.Id, UserId = designer.Id, RoleInProject = "Manager" });

        // PBS 节点归工厂；根节点由工厂本身承载，不再单独建 Root 节点。
        var area = new PbsNode { PlantId = plantA.Id, Code = "AREA-A", Name = "A 区", NodeType = PbsNodeType.Area, SortOrder = 1 };
        var unit = new PbsNode { PlantId = plantA.Id, ParentId = area.Id, Code = "CDU", Name = "常减压装置", NodeType = PbsNodeType.Unit, SortOrder = 2 };
        var loop = new PbsNode { PlantId = plantA.Id, ParentId = unit.Id, Code = "L-1001", Name = "压力控制回路", NodeType = PbsNodeType.Loop, SortOrder = 3 };
        var areaB = new PbsNode { PlantId = plantB.Id, Code = "AREA-LNG", Name = "接收站区", NodeType = PbsNodeType.Area, SortOrder = 1 };
        db.PbsNodes.AddRange(area, unit, loop, areaB);

        // 项目挂在工厂的顶层 PBS 节点上；DEMO-001 / DEMO-002 共用 A 区，DEMO-003 使用接收站区。
        project1.PbsRootNodeId = area.Id;
        project2.PbsRootNodeId = area.Id;
        project3.PbsRootNodeId = areaB.Id;

        var equipment = new Equipment
        {
            PlantId = plantA.Id,
            PbsNodeId = loop.Id,
            TagNo = "PT-1001",
            LoopNo = "L-1001",
            Name = "压力变送器",
            TypeCode = "PT",
            Discipline = Discipline.Instrument,
            Location = "A 区 / 常减压装置"
        };
        db.Equipments.Add(equipment);

        // 同一台设备同时纳入两个项目的设计范围。
        db.ProjectEquipments.AddRange(
            new ProjectEquipment { ProjectId = project1.Id, EquipmentId = equipment.Id },
            new ProjectEquipment { ProjectId = project2.Id, EquipmentId = equipment.Id });

        db.EquipmentSpecs.Add(new EquipmentSpec
        {
            EquipmentId = equipment.Id,
            SpecCode = "SPEC-PT-1001",
            SpecName = "压力变送器规格书",
            ContentJson = "{\"range\":\"0~1.6MPa\",\"output\":\"4~20mA\",\"accuracy\":\"0.075%\"}"
        });
        db.MaterialItems.Add(new MaterialItem
        {
            ProjectId = project1.Id,
            EquipmentId = equipment.Id,
            Code = "MAT-001",
            Name = "不锈钢管",
            Spec = "Φ14×2",
            Material = "316SS",
            Unit = "米",
            Quantity = 120
        });

        var dictionaryDefs = new (string Code, string Name, (string Code, string Name)[] Items)[]
        {
            ("DISCIPLINE", "专业", new[] { ("INS", "仪表"), ("TEL", "电信"), ("IT", "IT") }),
            ("EQUIPMENT_TYPE", "设备类型", new[]
            {
                ("PT", "压力变送器"), ("TT", "温度变送器"), ("FT", "流量计"),
                ("LV", "调节阀"), ("LT", "液位计"), ("AT", "分析仪")
            }),
            ("MATERIAL_CATEGORY", "材料分类", new[]
            {
                ("CABLE", "电缆"), ("CONDUIT", "穿管"), ("JB", "接线箱"),
                ("TERMINAL", "端子"), ("STEEL", "钢材"), ("VALVE", "阀门")
            }),
            ("PBS_LEVEL", "PBS 层级", new[]
            {
                ("AREA", "区域"), ("UNIT", "装置"), ("SYSTEM", "系统"), ("SUBSYSTEM", "子系统")
            }),
            ("DOC_STATUS", "文档状态", new[]
            {
                ("DRAFT", "草稿"), ("DESIGN", "设计中"), ("CHECK", "校核"),
                ("REVIEW", "审核"), ("APPROVED", "批准")
            }),
            ("UNIT", "计量单位", new[]
            {
                ("PCS", "个"), ("SET", "台"), ("KIT", "套"), ("M", "米"), ("PCS2", "根"), ("BATCH", "批")
            })
        };

        var sort = 0;
        foreach (var (code, name, items) in dictionaryDefs)
        {
            var type = new DictionaryType
            {
                Code = code,
                Name = name,
                IsSystem = true,
                SortOrder = ++sort
            };
            db.DictionaryTypes.Add(type);
            var itemSort = 0;
            foreach (var (itemCode, itemName) in items)
            {
                db.DictionaryItems.Add(new DictionaryItem
                {
                    TypeId = type.Id,
                    Code = itemCode,
                    Name = itemName,
                    SortOrder = ++itemSort
                });
            }
        }

        db.AuditLogs.Add(new AuditLog
        {
            UserId = admin.Id,
            UserName = admin.UserName,
            Action = "Seed",
            EntityType = "System",
            Detail = "初始化系统角色、用户、演示项目与编码字典"
        });

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// 幂等升级权限数据：补齐 CRUD 权限、把旧的 module.write 映射为增/改/删、
    /// 并把历史项目成员角色 Owner 归一为 Manager。不修改表结构，可在 EnsureCreated 后每次启动执行。
    /// </summary>
    public static async Task EnsurePermissionCatalogAsync(WinDesignDbContext db, CancellationToken ct = default)
    {
        var permissions = await db.Permissions.ToListAsync(ct);
        var byCode = permissions.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);

        var addedPermissions = new List<Permission>();
        foreach (var module in PermissionCatalog.Modules)
        {
            foreach (var action in PermissionCatalog.Actions)
            {
                var code = PermissionCatalog.Code(module.Code, action.Code);
                if (byCode.ContainsKey(code))
                {
                    continue;
                }

                var permission = new Permission
                {
                    Code = code,
                    Name = PermissionCatalog.DisplayName(module.Code, action.Code),
                    Module = module.Name
                };
                db.Permissions.Add(permission);
                byCode[code] = permission;
                addedPermissions.Add(permission);
            }
        }
        if (addedPermissions.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        // 模块显示名变更时同步已有权限名称；权限码保持不变，角色授权不受影响。
        var deviceModule = PermissionCatalog.Modules.Single(x => x.Code == "switches");
        var renamed = false;
        foreach (var permission in permissions.Where(x =>
                     x.Code.StartsWith("switches.", StringComparison.OrdinalIgnoreCase)))
        {
            var action = permission.Code["switches.".Length..];
            var name = PermissionCatalog.DisplayName("switches", action);
            if (permission.Name == name && permission.Module == deviceModule.Name)
            {
                continue;
            }

            permission.Name = name;
            permission.Module = deviceModule.Name;
            renamed = true;
        }
        if (renamed)
        {
            await db.SaveChangesAsync(ct);
        }

        var roles = await db.Roles
            .Include(x => x.RolePermissions)
                .ThenInclude(x => x.Permission)
            .ToListAsync(ct);

        var changed = false;
        var legacyMigrated = false;
        foreach (var role in roles)
        {
            var codes = role.RolePermissions
                .Select(x => x.Permission.Code)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // 新增模块权限时，按角色默认口径补授权，避免已建库升级后设计/只读用户直接 403。
            foreach (var permission in addedPermissions)
            {
                var shouldGrant =
                    string.Equals(role.Code, "Admin", StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(role.Code, "Designer", StringComparison.OrdinalIgnoreCase) &&
                     IsDesignerDefault(permission.Code)) ||
                    (string.Equals(role.Code, "Viewer", StringComparison.OrdinalIgnoreCase) &&
                     permission.Code.EndsWith(".read", StringComparison.OrdinalIgnoreCase));
                if (!shouldGrant || !codes.Add(permission.Code))
                {
                    continue;
                }

                db.RolePermissions.Add(new RolePermission
                {
                    RoleId = role.Id,
                    PermissionId = permission.Id
                });
                changed = true;
            }

            foreach (var module in PermissionCatalog.Modules)
            {
                if (!codes.Contains(module.Code + ".write"))
                {
                    continue;
                }

                foreach (var action in new[] { "create", "update", "delete" })
                {
                    var code = PermissionCatalog.Code(module.Code, action);
                    if (codes.Add(code))
                    {
                        db.RolePermissions.Add(new RolePermission
                        {
                            RoleId = role.Id,
                            PermissionId = byCode[code].Id
                        });
                        changed = true;
                    }
                }
            }

            // 旧的 module.write 授权只用于本次迁移，迁移后移除，避免每次启动重复添加。
            var legacyLinks = role.RolePermissions
                .Where(x => x.Permission.Code.EndsWith(".write", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (legacyLinks.Count > 0)
            {
                db.RolePermissions.RemoveRange(legacyLinks);
                changed = true;
                legacyMigrated = true;
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }

        // 旧库迁移时，管理员类补齐全部 CRUD 权限（旧库没有 reports.write，迁移映射不到）。
        if (legacyMigrated)
        {
            var adminRole = await db.Roles
                .Include(x => x.RolePermissions)
                    .ThenInclude(x => x.Permission)
                .SingleOrDefaultAsync(x => x.Code == "Admin", ct);
            if (adminRole is not null)
            {
                var adminCodes = adminRole.RolePermissions
                    .Select(x => x.Permission.Code)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var adminAdded = false;
                foreach (var code in PermissionCatalog.AllCodes())
                {
                    if (adminCodes.Add(code))
                    {
                        db.RolePermissions.Add(new RolePermission
                        {
                            RoleId = adminRole.Id,
                            PermissionId = byCode[code].Id
                        });
                        adminAdded = true;
                    }
                }

                if (adminAdded)
                {
                    await db.SaveChangesAsync(ct);
                }
            }
        }

        var members = await db.ProjectMembers.ToListAsync(ct);
        foreach (var member in members.Where(x =>
                     string.Equals(x.RoleInProject, "Owner", StringComparison.OrdinalIgnoreCase)))
        {
            member.RoleInProject = "Manager";
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// 设备类型目录：为内置类型补齐「所属专业」，并补入设备样本库使用的电信类型。
    /// 只补专业和缺失项，不覆盖管理员改过的名称。
    /// </summary>
    public static async Task EnsureEquipmentTypeCatalogAsync(
        WinDesignDbContext db,
        CancellationToken ct = default)
    {
        var type = await db.DictionaryTypes.SingleOrDefaultAsync(x => x.Code == "EQUIPMENT_TYPE", ct);
        if (type is null)
        {
            return;
        }

        var items = await db.DictionaryItems.Where(x => x.TypeId == type.Id).ToListAsync(ct);
        var byCode = items.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
        var nextSort = items.Count == 0 ? 0 : items.Max(x => x.SortOrder);

        // 内置仪表类型补专业；不动管理员改过的名称。
        var instrumentDefs = new (string Code, string Name, string Discipline)[]
        {
            ("PT", "压力变送器", "Instrument"),
            ("TT", "温度变送器", "Instrument"),
            ("FT", "流量计", "Instrument"),
            ("LV", "调节阀", "Instrument"),
            ("LT", "液位计", "Instrument"),
            ("AT", "分析仪", "Instrument")
        };

        foreach (var (code, name, discipline) in instrumentDefs)
        {
            if (byCode.TryGetValue(code, out var item))
            {
                if (DictionaryItemExtras.GetDiscipline(item.ExtraJson) is null)
                {
                    item.ExtraJson = DictionaryItemExtras.SetDiscipline(item.ExtraJson, discipline);
                }
                continue;
            }

            var added = new DictionaryItem
            {
                TypeId = type.Id,
                Code = code,
                Name = name,
                SortOrder = ++nextSort,
                ExtraJson = DictionaryItemExtras.SetDiscipline(null, discipline)
            };
            db.DictionaryItems.Add(added);
            items.Add(added);
            byCode[code] = added;
        }

        // 设备样本库需要「接入交换机 / PoE 交换机 / 机柜」三类角色类型。
        // 目录里已有同类类型（例如管理员自建的 SW-ACC / SW-POE / ITC）时不重复补种。
        var roleDefs = new (string Code, string Name, string Discipline, Func<DictionaryItem, bool> Match)[]
        {
            ("SW", "接入交换机", "Telecom",
                x => x.Name.Contains("接入", StringComparison.Ordinal) &&
                     x.Name.Contains("交换机", StringComparison.Ordinal)),
            ("POE", "PoE 交换机", "Telecom",
                x => x.Name.Contains("PoE", StringComparison.OrdinalIgnoreCase)),
            ("CAB", "机柜", "Telecom",
                x => x.Name.Contains("机柜", StringComparison.Ordinal))
        };

        foreach (var (code, name, discipline, match) in roleDefs)
        {
            if (items.Any(match) || byCode.ContainsKey(code))
            {
                continue;
            }

            var added = new DictionaryItem
            {
                TypeId = type.Id,
                Code = code,
                Name = name,
                SortOrder = ++nextSort,
                ExtraJson = DictionaryItemExtras.SetDiscipline(null, discipline)
            };
            db.DictionaryItems.Add(added);
            items.Add(added);
            byCode[code] = added;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// 设备样本库按编码幂等补齐常用规格（交换机 + 机柜），
    /// 已有样本不会被覆盖，新增样本随版本升级自动补入。
    /// 旧库的样本只有 SwitchType 枚举，这里按旧类别回填专业与设备类型编码。
    /// </summary>
    public static async Task EnsureSwitchModelsAsync(WinDesignDbContext db, CancellationToken ct = default)
    {
        var models = await db.SwitchModels.ToListAsync(ct);
        var types = await db.DictionaryItems
            .Where(x => x.Type.Code == "EQUIPMENT_TYPE")
            .ToListAsync(ct);
        var byCode = types
            .GroupBy(x => x.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // 旧版样本只有 SwitchType 枚举：按角色匹配目录中的类型（优先管理员自建的类型）。
        DictionaryItem? BestFor(SwitchType legacy, string? excludeCode)
        {
            var candidates = types
                .Where(x => !string.Equals(x.Code, excludeCode, StringComparison.OrdinalIgnoreCase))
                .ToList();

            return legacy switch
            {
                SwitchType.Access => candidates.FirstOrDefault(x =>
                                         x.Name.Contains("接入", StringComparison.Ordinal) &&
                                         x.Name.Contains("交换机", StringComparison.Ordinal))
                                     ?? candidates.FirstOrDefault(x =>
                                         x.Name.Contains("交换机", StringComparison.Ordinal) &&
                                         !x.Name.Contains("PoE", StringComparison.OrdinalIgnoreCase))
                                     ?? candidates.FirstOrDefault(x => x.Code == "SW"),
                SwitchType.PoE => candidates.FirstOrDefault(x =>
                                      x.Name.Contains("PoE", StringComparison.OrdinalIgnoreCase))
                                  ?? candidates.FirstOrDefault(x => x.Code == "POE")
                                  ?? candidates.FirstOrDefault(x => x.Code == "SW"),
                SwitchType.Cabinet => candidates.FirstOrDefault(x =>
                                          x.Name.Contains("机柜", StringComparison.Ordinal))
                                      ?? candidates.FirstOrDefault(x => x.Code == "CAB"),
                _ => null
            };
        }

        // 本次迁移早期补种的通用编码；一旦目录里存在更贴切的角色类型就改绑过去。
        var generatedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SW", "POE", "CAB"
        };

        var changed = false;
        foreach (var model in models)
        {
            var current = string.IsNullOrWhiteSpace(model.TypeCode)
                ? null
                : byCode.GetValueOrDefault(model.TypeCode);

            // 已手工选定的类型不动；只有未填或仍指向通用编码且有更贴切类型时才回填。
            var needsBackfill = current is null ||
                (generatedCodes.Contains(model.TypeCode!) && BestFor(model.SwitchType, model.TypeCode) is not null);
            if (!needsBackfill)
            {
                continue;
            }

            var best = BestFor(model.SwitchType, model.TypeCode);
            if (best is null || string.Equals(model.TypeCode, best.Code, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            model.TypeCode = best.Code;
            model.Discipline = DictionaryItemExtras.GetDiscipline(best.ExtraJson)
                               ?? model.Discipline
                               ?? "Telecom";
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }

        var known = models.Select(x => x.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var defaults = new[]
        {
            new SwitchModel
            {
                Code = "SW-24A", Name = "24 口接入交换机",
                Discipline = "Telecom", TypeCode = "SW", SwitchType = SwitchType.Access,
                ElectricalPorts = 24, UplinkPorts = 4, SortOrder = 1
            },
            new SwitchModel
            {
                Code = "SW-48A", Name = "48 口接入交换机",
                Discipline = "Telecom", TypeCode = "SW", SwitchType = SwitchType.Access,
                ElectricalPorts = 48, UplinkPorts = 4, SortOrder = 2
            },
            new SwitchModel
            {
                Code = "SW-24P", Name = "24 口 PoE 交换机",
                Discipline = "Telecom", TypeCode = "POE", SwitchType = SwitchType.PoE,
                ElectricalPorts = 24, UplinkPorts = 4, SortOrder = 3
            },
            new SwitchModel
            {
                Code = "SW-48P", Name = "48 口 PoE 交换机",
                Discipline = "Telecom", TypeCode = "POE", SwitchType = SwitchType.PoE,
                ElectricalPorts = 48, UplinkPorts = 4, SortOrder = 4
            },
            new SwitchModel
            {
                Code = "CAB-42U", Name = "42U 标准机柜",
                Discipline = "Telecom", TypeCode = "CAB", SwitchType = SwitchType.Cabinet,
                ElectricalPorts = 0, SortOrder = 5
            }
        };

        var added = defaults.Where(x => !known.Contains(x.Code)).ToList();
        if (added.Count == 0)
        {
            return;
        }

        db.SwitchModels.AddRange(added);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// 演示用规格书参数库与模板（幂等）：仅在参数库为空时写入，已有数据不覆盖。
    /// 模板只定义参数编排，不绑定具体设备。
    /// </summary>
    public static async Task EnsureSpecTemplateCatalogAsync(
        WinDesignDbContext db,
        CancellationToken ct = default)
    {
        if (await db.SpecParameters.AnyAsync(ct))
        {
            return;
        }

        var range = new SpecParameter
        {
            Code = "P_RANGE",
            Name = "量程",
            ValueType = SpecParameterValueType.Number,
            Unit = "MPa",
            DefaultValue = "0~1.6",
            Description = "测量范围，按工况填写上下限。",
            SortOrder = 10
        };
        var output = new SpecParameter
        {
            Code = "P_OUTPUT",
            Name = "输出信号",
            ValueType = SpecParameterValueType.Option,
            OptionsJson = SpecParameterOptions.Serialize(new[] { "4~20mA", "0~10V", "HART" }),
            DefaultValue = "4~20mA",
            SortOrder = 20
        };
        var accuracy = new SpecParameter
        {
            Code = "P_ACCURACY",
            Name = "精度等级",
            ValueType = SpecParameterValueType.Option,
            OptionsJson = SpecParameterOptions.Serialize(new[] { "0.1", "0.2", "0.5", "1.0" }),
            DefaultValue = "0.5",
            SortOrder = 30
        };
        var material = new SpecParameter
        {
            Code = "P_MATERIAL",
            Name = "接液材质",
            ValueType = SpecParameterValueType.Text,
            DefaultValue = "304",
            SortOrder = 40
        };

        var template = new SpecTemplate
        {
            Code = "TPL-INSTRUMENT-GENERAL",
            Name = "仪表通用规格书",
            Discipline = Discipline.Instrument,
            Version = 1,
            Description = "仪表类设备的通用参数编排；设备类型不限。",
            SortOrder = 10
        };
        template.Parameters.Add(new SpecTemplateParameter
        {
            Parameter = range, IsRequired = true, SortOrder = 0
        });
        template.Parameters.Add(new SpecTemplateParameter
        {
            Parameter = output, IsRequired = true, SortOrder = 1
        });
        template.Parameters.Add(new SpecTemplateParameter
        {
            Parameter = accuracy, SortOrder = 2
        });
        template.Parameters.Add(new SpecTemplateParameter
        {
            Parameter = material, SortOrder = 3
        });

        db.SpecParameters.AddRange(range, output, accuracy, material);
        db.SpecTemplates.Add(template);
        db.AuditLogs.Add(new AuditLog
        {
            UserName = "system",
            Action = "Seed",
            EntityType = "SpecTemplate",
            EntityId = template.Id.ToString(),
            Detail = "初始化演示规格书参数库与模板"
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// 通用选项字典（幂等）：
    /// 1) 补种材料单位/材质两个系统字典，并把历史自由文本值纳入；
    /// 2) 把规格书单选参数的 OptionsJson 迁移为「每个参数一份字典」并回填 OptionsJson 投影。
    /// </summary>
    public static async Task EnsureOptionDictionariesAsync(
        WinDesignDbContext db,
        CancellationToken ct = default)
    {
        var unitResult = await EnsureSystemDictionaryAsync(
            db, OptionDictionaryCodes.MaterialUnit, "材料单位",
            new[] { "个", "套", "台", "米", "千克", "件", "组", "块" }, 10, ct);
        var materialResult = await EnsureSystemDictionaryAsync(
            db, OptionDictionaryCodes.MaterialMaterial, "材料材质",
            new[] { "304", "304SS", "316", "316SS", "碳钢", "PVC" }, 20, ct);

        // 只有首次创建时才把历史自由文本纳入；之后管理员删掉的值不会被启动再次加回。
        if (unitResult.Created)
        {
            var units = await db.MaterialItems.AsNoTracking()
                .Select(x => x.Unit)
                .Distinct()
                .ToListAsync(ct);
            AddMissingDictionaryValues(unitResult.Dictionary, units);
        }
        if (materialResult.Created)
        {
            var materials = await db.MaterialItems.AsNoTracking()
                .Where(x => x.Material != null && x.Material != "")
                .Select(x => x.Material!)
                .Distinct()
                .ToListAsync(ct);
            AddMissingDictionaryValues(materialResult.Dictionary, materials);
        }

        var optionParameters = await db.SpecParameters
            .Where(x => x.ValueType == SpecParameterValueType.Option)
            .ToListAsync(ct);

        foreach (var parameter in optionParameters)
        {
            var code = OptionDictionaryCodes.ForSpecParameter(parameter.Code);
            var dictionary = await db.OptionDictionaries
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Code == code, ct);

            if (dictionary is null)
            {
                dictionary = new OptionDictionary
                {
                    Code = code,
                    Name = parameter.Name,
                    SortOrder = parameter.SortOrder
                };
                db.OptionDictionaries.Add(dictionary);
            }

            // 字典为空时，把参数原来的可选值搬进来（首次迁移，或字典被手工清空后的兜底）。
            if (dictionary.Items.Count == 0)
            {
                var order = 0;
                foreach (var value in SpecParameterOptions.Parse(parameter.OptionsJson))
                {
                    dictionary.Items.Add(new OptionDictionaryItem
                    {
                        Value = value,
                        SortOrder = order++
                    });
                }
            }

            parameter.OptionDictionaryId = dictionary.Id;
            parameter.OptionsJson = DictionaryOptionsJson(dictionary);
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task<(OptionDictionary Dictionary, bool Created)> EnsureSystemDictionaryAsync(
        WinDesignDbContext db,
        string code,
        string name,
        IReadOnlyList<string> defaultValues,
        int sortOrder,
        CancellationToken ct)
    {
        var dictionary = await db.OptionDictionaries
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Code == code, ct);
        if (dictionary is not null)
        {
            if (!dictionary.IsSystem)
            {
                dictionary.IsSystem = true;
            }
            return (dictionary, false);
        }

        dictionary = new OptionDictionary
        {
            Code = code,
            Name = name,
            IsSystem = true,
            IsActive = true,
            SortOrder = sortOrder
        };
        AddMissingDictionaryValues(dictionary, defaultValues);
        db.OptionDictionaries.Add(dictionary);
        return (dictionary, true);
    }

    private static void AddMissingDictionaryValues(
        OptionDictionary dictionary,
        IEnumerable<string?> values)
    {
        var known = dictionary.Items
            .Select(x => x.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nextSort = dictionary.Items.Count == 0
            ? 0
            : dictionary.Items.Max(x => x.SortOrder) + 1;

        foreach (var raw in values)
        {
            var value = (raw ?? string.Empty).Trim();
            if (value.Length == 0 || !known.Add(value))
            {
                continue;
            }

            dictionary.Items.Add(new OptionDictionaryItem
            {
                Value = value,
                SortOrder = nextSort++
            });
        }
    }

    private static string? DictionaryOptionsJson(OptionDictionary dictionary) =>
        SpecParameterOptions.Serialize(dictionary.Items
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Value));

    private static bool IsDesignerDefault(string code)
    {
        if (code == "reports.read" || code == "switches.read")
        {
            return true;
        }

        var module = code[..code.IndexOf('.')];
        return module is "projects" or "dictionaries" or "pbs" or "equipment" or
            "specs" or "materials" or "telecom";
    }
}
