using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Wpf.Ui.Controls;
using WinDesign.Client.ViewModels;

namespace WinDesign.Client.Views;

public partial class LoginWindow : FluentWindow
{
    private LoginViewModel? _viewModel;
    private bool _passwordVisible;

    public LoginWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.LoginSucceeded -= OnLoginSucceeded;
        }

        _viewModel = DataContext as LoginViewModel;
        if (_viewModel is not null)
        {
            _viewModel.LoginSucceeded += OnLoginSucceeded;
        }
    }

    private void OnLoginSucceeded(object? sender, EventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnLoginClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is LoginViewModel viewModel)
        {
            viewModel.Password = GetPassword();
            viewModel.LoginCommand.Execute(null);
        }
    }

    /// <summary>当前是否以明文显示密码。</summary>
    private string GetPassword() => _passwordVisible ? PasswordVisible.Text : PasswordInput.Password;

    /// <summary>鼠标悬停在眼睛按钮上时临时显示明文，移开后恢复掩码。</summary>
    private void OnPasswordEyeMouseEnter(object sender, MouseEventArgs e)
        => SetPasswordVisible(true);

    private void OnPasswordEyeMouseLeave(object sender, MouseEventArgs e)
        => SetPasswordVisible(false);

    private void SetPasswordVisible(bool visible)
    {
        if (_passwordVisible == visible)
        {
            return;
        }

        _passwordVisible = visible;

        if (_passwordVisible)
        {
            PasswordVisible.Text = PasswordInput.Password;
            PasswordInput.Visibility = Visibility.Collapsed;
            PasswordVisible.Visibility = Visibility.Visible;
            PasswordEyeButton.ToolTip = "移开鼠标恢复掩码";
            PasswordEyeButton.Foreground = (Brush)FindResource("AccentBrush");
            PasswordVisible.Focus();
            PasswordVisible.CaretIndex = PasswordVisible.Text.Length;
        }
        else
        {
            // PasswordBox 只能单向读取，恢复掩码前必须把可能被编辑过的明文回写。
            PasswordInput.Password = PasswordVisible.Text;
            PasswordVisible.Visibility = Visibility.Collapsed;
            PasswordInput.Visibility = Visibility.Visible;
            PasswordEyeButton.ToolTip = "悬停显示密码";
            PasswordEyeButton.Foreground = (Brush)FindResource("TextSecondaryBrush");
            PasswordInput.Focus();
        }
    }
}
