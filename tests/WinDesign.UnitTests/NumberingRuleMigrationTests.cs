using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WinDesign.Contracts.Numbering;
using WinDesign.Domain.Entities;
using WinDesign.Infrastructure;

namespace WinDesign.UnitTests;

public class NumberingRuleMigrationTests
{
    [Fact]
    public async Task LegacyFixedRule_IsMigratedToOrderedSegments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"windesign-migrate-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<WinDesignDbContext>()
                .UseSqlite($"Data Source={path}")
                .Options;

            await using (var db = new WinDesignDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();

                var plant = new Plant { Code = "P1", Name = "工厂一" };
                var project = new Project { Plant = plant, Code = "PRJ", Name = "项目一" };
                db.Plants.Add(plant);
                db.Projects.Add(project);
                db.NumberingRules.Add(new NumberingRule
                {
                    Project = project,
                    PrefixField = NumberingFields.UnitCode,
                    PrefixSeparator = "-",
                    PrefixLength = 4,
                    EquipmentTypeField = NumberingFields.EquipmentTypeCode,
                    TypeSeparator = "-",
                    TypeLength = 10,
                    SequenceLength = 5,
                    Suffix = "Z",
                    SuffixLength = 2
                });
                await db.SaveChangesAsync();
            }

            await using (var db = new WinDesignDbContext(options))
            {
                await DatabaseSchemaUpgrader.EnsureAsync(db);

                var rule = await db.NumberingRules
                    .Include(x => x.Segments)
                    .SingleAsync();
                var segments = rule.Segments.OrderBy(x => x.SortOrder).ToList();

                Assert.Equal(4, segments.Count);
                Assert.Equal(NumberingFields.UnitCode, segments[0].Source);
                Assert.Equal("-", segments[0].Separator);
                Assert.Equal(4, segments[0].Length);
                Assert.Equal(NumberingFields.EquipmentTypeCode, segments[1].Source);
                Assert.Equal(10, segments[1].Length);
                Assert.Equal(NumberingFields.Sequence, segments[2].Source);
                Assert.Equal(5, segments[2].Length);
                Assert.Equal(NumberingFields.Suffix, segments[3].Source);
                Assert.Equal(2, segments[3].Length);
                // 旧固定后缀文本不再参与位号。
                Assert.Null(segments[3].FixedText);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
