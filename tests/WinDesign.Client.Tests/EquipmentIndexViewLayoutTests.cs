using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using WinDesign.Client.Services;
using WinDesign.DesignClient.ViewModels;
using WinDesign.DesignClient.Views;
using WinDesign.Contracts.Equipment;

namespace WinDesign.Client.Tests;

public sealed class EquipmentIndexViewLayoutTests
{
    [Fact]
    public void EquipmentGrid_AllowsInlineEditExceptTagColumn()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new WinDesign.DesignClient.App();
                app.InitializeComponent();

                var api = new FakeApiClient();
                api.AddDefaultPbsRoot();
                var project = api.Project;
                api.Equipments.Add(new EquipmentDto
                {
                    Id = Guid.NewGuid(),
                    PlantId = api.Plant.Id,
                    ProjectId = project.Id,
                    PbsNodeId = api.PbsRoot.Id,
                    PbsNodeCode = api.PbsRoot.Code,
                    TagNo = "T-0001",
                    Name = "测试设备",
                    Discipline = "Instrument",
                    Quantity = 1,
                    CreatedAt = DateTime.UtcNow
                });

                var viewModel = new EquipmentIndexViewModel(
                    api.CreateSession(),
                    new ProjectContext { CurrentProject = project });
                viewModel.RefreshAsync().GetAwaiter().GetResult();

                var view = new EquipmentIndexView { DataContext = viewModel };
                var window = new Window { Content = view, Width = 1200, Height = 600 };
                window.Show();
                view.UpdateLayout();

                var frozenGrid = (DataGrid)view.FindName("FrozenEquipmentGrid")!;
                var scrollGrid = (DataGrid)view.FindName("EquipmentGrid")!;
                Assert.False(scrollGrid.IsReadOnly);

                Assert.True(FindColumn(frozenGrid, scrollGrid, "位号").IsReadOnly);
                Assert.False(FindColumn(frozenGrid, scrollGrid, "名称").IsReadOnly);
                // 建筑物列使用单元格内常驻下拉框，不进入 DataGrid 编辑事务。
                Assert.True(FindColumn(frozenGrid, scrollGrid, "所属建筑物").IsReadOnly);
                Assert.False(FindColumn(frozenGrid, scrollGrid, "安装位置").IsReadOnly);

                window.Close();
                app.Shutdown();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    private static DataGridColumn FindColumn(DataGrid frozenGrid, DataGrid scrollGrid, string header)
    {
        foreach (var grid in new[] { frozenGrid, scrollGrid })
        {
            var column = grid.Columns.FirstOrDefault(x => x.Header?.ToString() == header);
            if (column is not null)
            {
                return column;
            }
        }

        throw new InvalidOperationException("column not found: " + header);
    }
}
