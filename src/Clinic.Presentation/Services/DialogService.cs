using System.Windows;

namespace Clinic.Presentation.Services;

/// <summary>
/// 对话框服务默认实现，基于WPF MessageBox。
/// </summary>
public class DialogService : IDialogService
{
    public void ShowMessage(string message, string title = "提示")
    {
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void ShowWarning(string message, string title = "警告")
    {
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void ShowError(string message, string title = "错误")
    {
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public bool ShowConfirm(string message, string title = "确认")
    {
        var result = MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question);
        return result == MessageBoxResult.Yes;
    }

    public MessageBoxResult ShowDialog(string message, string title, MessageBoxButton buttons, MessageBoxImage icon)
    {
        return MessageBox.Show(message, title, buttons, icon);
    }
}

/// <summary>
/// 静态对话框入口：供启动早期（DI 容器尚未可用）与少数无法注入 IDialogService 的场景使用。
/// 容器可用时统一走 IDialogService，保证 UI 提示只有一个实现出口。
/// </summary>
public static class AppDialog
{
    public static void ShowMessage(string message, string title = "提示")
    {
        var service = Resolve();
        if (service is not null) service.ShowMessage(message, title);
        else MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public static void ShowWarning(string message, string title = "警告")
    {
        var service = Resolve();
        if (service is not null) service.ShowWarning(message, title);
        else MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public static void ShowError(string message, string title = "错误")
    {
        var service = Resolve();
        if (service is not null) service.ShowError(message, title);
        else MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    /// <summary>从当前应用容器解析对话框服务；启动失败等早期阶段返回 null。</summary>
    private static IDialogService? Resolve()
    {
        if (System.Windows.Application.Current is not App)
            return null;

        try
        {
            return App.Services.GetService(typeof(IDialogService)) as IDialogService;
        }
        catch (InvalidOperationException)
        {
            // Host 尚未构建完成（如启动阶段异常），回退到 MessageBox
            return null;
        }
    }
}
