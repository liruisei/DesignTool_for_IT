using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using WinDesign.Contracts.Equipment;

namespace WinDesign.Client.Tests;

public sealed class DataGridInitOnlyEditTests
{
    [Fact]
    public void InitOnlyPbsNodeId_CanBeSetByReflection()
    {
        var dto = new EquipmentDto();
        var id = Guid.NewGuid();
        typeof(EquipmentDto)
            .GetProperty(nameof(EquipmentDto.PbsNodeId))!
            .SetValue(dto, id);
        Assert.Equal(id, dto.PbsNodeId);
    }

    [Fact]
    public void EquipmentDto_PropertyDescriptor_IsWritable()
    {
        var dto = new EquipmentDto { TagNo = "T-0001", Name = "原名称" };
        var descriptor = System.ComponentModel.TypeDescriptor.GetProperties(dto)[nameof(EquipmentDto.Name)]!;

        Assert.False(descriptor.IsReadOnly);
        descriptor.SetValue(dto, "行内名称");
        Assert.Equal("行内名称", dto.Name);
    }

    private static void Pump(Dispatcher dispatcher, DispatcherPriority priority)
    {
        var frame = new DispatcherFrame();
        dispatcher.BeginInvoke(priority, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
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
}
