using System.Threading;
using System.Windows.Controls;
using System.Windows.Data;
using WinDesign.Client.ViewModels;
using WinDesign.Contracts.Equipment;

namespace WinDesign.Client.Tests;

public sealed class EquipmentDraftRowTests
{
    [Fact]
    public void EquipmentDto_HasParameterlessConstructor()
    {
        var dto = Activator.CreateInstance<EquipmentDto>();
        Assert.NotNull(dto);
        Assert.Equal(Guid.Empty, dto.Id);
    }

    [Fact]
    public void InitOnlyNullableGuid_CanBeSetByComboBoxSelectedValue()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var id = Guid.NewGuid();
                var dto = new EquipmentDto();
                var combo = new ComboBox
                {
                    SelectedValuePath = "Id",
                    DisplayMemberPath = "Display",
                    ItemsSource = new[] { new PbsNodeOption(id, "B1") }
                };
                BindingOperations.SetBinding(
                    combo,
                    ComboBox.SelectedValueProperty,
                    new Binding(nameof(EquipmentDto.PbsNodeId))
                    {
                        Source = dto,
                        Mode = BindingMode.TwoWay,
                        UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                    });

                combo.SelectedValue = id;

                Assert.Equal(id, dto.PbsNodeId);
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
            throw error;
        }
    }

    [Fact]
    public void InitOnlyProperty_CanBeWrittenByWpfBinding()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dto = new EquipmentDto();
                var textBox = new TextBox();
                BindingOperations.SetBinding(
                    textBox,
                    TextBox.TextProperty,
                    new Binding(nameof(EquipmentDto.TagNo))
                    {
                        Source = dto,
                        Mode = BindingMode.TwoWay,
                        UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                    });

                textBox.Text = "1279-SW-ACC-0001";

                Assert.Equal("1279-SW-ACC-0001", dto.TagNo);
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
            throw error;
        }
    }
}
